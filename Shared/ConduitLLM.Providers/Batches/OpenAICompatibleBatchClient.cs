using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Providers.Authentication;
using ConduitLLM.Providers.Http;

namespace ConduitLLM.Providers.Batches;

/// <summary>One immutable account binding for the file-based OpenAI, Groq and DeepInfra protocols.</summary>
internal sealed class OpenAICompatibleBatchClient : IBatchProviderClient, IRecoverableBatchResults
{
    private readonly IHttpClientFactory _clients;
    private readonly Uri _baseUri;
    private readonly string _apiKey;
    private readonly string? _modelAlias;
    private readonly IReadOnlyList<KeyValuePair<string, string>> _headers;

    public BatchProviderCapabilities Capabilities { get; }

    internal OpenAICompatibleBatchClient(Provider provider, ProviderKeyCredential credential, IHttpClientFactory httpClientFactory, string? apiKey)
        : this(BatchProviderEndpoint.Resolve(provider, credential), httpClientFactory, apiKey, null) { }

    internal OpenAICompatibleBatchClient(BatchProviderEndpoint endpoint, IHttpClientFactory httpClientFactory, string? apiKey, string? modelAlias)
    {
        Capabilities = BatchProviderCatalog.Get(endpoint.Account.ProviderType);
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Any(c => c <= ' ' || c > '~'))
            throw new ConfigurationException("The pinned batch credential has no usable API key.");
        _baseUri = endpoint.BaseUri;
        _headers = endpoint.Headers;
        _apiKey = apiKey;
        _modelAlias = modelAlias;
        _clients = httpClientFactory;
    }

    public async Task<BatchProviderFile> UploadAsync(Stream input, long bytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead) throw new ArgumentException("Batch input must be readable.", nameof(input));
        if (bytes < 1 || bytes > Capabilities.MaxFileBytes) throw new ArgumentOutOfRangeException(nameof(bytes));

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("batch"), "purpose");
        form.Add(new BatchRequestContent(input, bytes, "application/jsonl"), "file", "batch.jsonl");
        using var request = Request(HttpMethod.Post, "files", form);
        return await ReadMetadataAsync(request, BatchResponseParser.ParseFile, cancellationToken);
    }

    public async Task<BatchProviderJob> CreateAsync(BatchSubmission submission, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(submission);
        ArgumentException.ThrowIfNullOrWhiteSpace(submission.InputFileId);
        Capabilities.Validate(submission.Model, submission.ModelSupportsBatch, submission.Endpoint,
            submission.CompletionWindow, submission.Bytes, submission.RequestCount);

        var body = new BatchCreateRequest(submission.InputFileId, submission.Endpoint, submission.CompletionWindow, submission.Metadata);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body, BatchRequestJsonContext.Default.BatchCreateRequest);
        using var input = new MemoryStream(bytes, writable: false);
        using var request = Request(HttpMethod.Post, "batches", new BatchRequestContent(input, bytes.Length, "application/json"));
        return await ReadMetadataAsync(request, root =>
        {
            var job = BatchResponseParser.ParseJob(root);
            if (job.InputFileId != null && job.InputFileId != submission.InputFileId)
                throw new InvalidDataException("The provider returned a batch for another input file.");
            return job;
        }, cancellationToken, creating: true);
    }

    public Task<BatchProviderJob> GetAsync(string jobId, CancellationToken cancellationToken = default) =>
        ReadJobAsync(jobId, cancel: false, cancellationToken);

    public Task<BatchProviderJob> CancelAsync(string jobId, CancellationToken cancellationToken = default) =>
        ReadJobAsync(jobId, cancel: true, cancellationToken);

    private async Task<BatchProviderJob> ReadJobAsync(string id, bool cancel, CancellationToken ct)
    {
        using var request = Request(cancel ? HttpMethod.Post : HttpMethod.Get, $"batches/{Segment(id)}" + (cancel ? "/cancel" : ""));
        var job = await ReadMetadataAsync(request, BatchResponseParser.ParseJob, ct);
        if (job.Id != id)
            throw new BatchProviderException(BatchFailureKind.InvalidResponse, "The provider returned a different batch ID.");
        return job;
    }

    public async Task DeleteFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        if (!Capabilities.SupportsFileDeletion) throw new NotSupportedException("This provider does not support file deletion.");
        using var request = Request(HttpMethod.Delete, $"files/{Segment(fileId)}");
        using var client = _clients.CreateClient(ProviderHttpClientNames.Batch);
        using var response = await SendAsync(client, request, false, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NoContent) return;
        await ParseMetadataAsync(response, root =>
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("deleted", out var deleted) ||
                deleted.ValueKind != JsonValueKind.True ||
                (root.TryGetProperty("id", out var id) && (id.ValueKind != JsonValueKind.String || id.GetString() != fileId)))
                throw new InvalidDataException("The provider did not confirm deletion of the requested file.");
            return true;
        }, false, client.Timeout, cancellationToken);
    }

    public async Task DownloadFileAsync(string fileId, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite) throw new ArgumentException("The destination must be writable.", nameof(destination));
        using var request = Request(HttpMethod.Get, $"files/{Segment(fileId)}/content");
        using var client = _clients.CreateClient(ProviderHttpClientNames.Batch);
        using var response = await SendAsync(client, request, false, cancellationToken);
        try
        {
            if (_modelAlias is null)
                await response.Content.CopyToAsync(destination, cancellationToken);
            else
                await BatchResponseParser.CopyResultsAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                    destination, _modelAlias, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw InvalidResponse(ex, false, response.StatusCode);
        }
        catch (Exception ex) when (TransportFailure(ex, cancellationToken))
        {
            throw TransportError(ex, false);
        }
    }

    public IAsyncEnumerable<BatchProviderRow> ReadResultsAsync(string fileId, CancellationToken cancellationToken = default) =>
        ReadRowsAsync(fileId, null, cancellationToken);

    public IAsyncEnumerable<BatchProviderRow> ReadAvailableResultsAsync(string fileId, Action<int> invalidLine,
        CancellationToken cancellationToken = default) => ReadRowsAsync(fileId, invalidLine, cancellationToken);

    private async IAsyncEnumerable<BatchProviderRow> ReadRowsAsync(string fileId, Action<int>? invalidLine,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var request = Request(HttpMethod.Get, $"files/{Segment(fileId)}/content");
        using var client = _clients.CreateClient(ProviderHttpClientNames.Batch);
        using var response = await SendAsync(client, request, false, cancellationToken);
        Stream stream;
        try
        {
            stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        }
        catch (Exception ex) when (TransportFailure(ex, cancellationToken))
        {
            throw TransportError(ex, false);
        }
        await using var rows = BatchResponseParser.ParseRowsAsync(stream, cancellationToken, _modelAlias, invalidLine)
            .GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            try
            {
                if (!await rows.MoveNextAsync()) yield break;
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                throw InvalidResponse(ex, false, response.StatusCode);
            }
            catch (Exception ex) when (TransportFailure(ex, cancellationToken))
            {
                throw TransportError(ex, false);
            }
            yield return rows.Current;
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, new Uri(_baseUri, path)) { Content = content };
        request.Headers.UserAgent.ParseAdd("ConduitLLM");
        foreach (var header in _headers) request.Headers.Add(header.Key, header.Value);
        BearerTokenStrategy.Instance.ApplyAuthentication(request, _apiKey);
        return request;
    }

    private static string Segment(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id is "." or "..") throw new ArgumentException("Invalid provider ID.", nameof(id));
        return Uri.EscapeDataString(id);
    }

    private async Task<T> ReadMetadataAsync<T>(HttpRequestMessage request, Func<JsonElement, T> parse, CancellationToken ct, bool creating = false)
    {
        using var client = _clients.CreateClient(ProviderHttpClientNames.Batch);
        using var response = await SendAsync(client, request, creating, ct);
        return await ParseMetadataAsync(response, parse, creating, client.Timeout, ct);
    }

    // ResponseHeadersRead ends HttpClient's timeout at the headers. Bound control bodies
    // independently while leaving large file streams under the caller's cancellation token.
    private static async Task<JsonDocument> ReadJsonAsync(HttpContent content, int limit, TimeSpan timeout, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        await content.LoadIntoBufferAsync(limit, deadline.Token);
        return JsonDocument.Parse(await content.ReadAsByteArrayAsync(deadline.Token),
            new JsonDocumentOptions { AllowDuplicateProperties = false });
    }

    private static async Task<T> ParseMetadataAsync<T>(HttpResponseMessage response, Func<JsonElement, T> parse,
        bool creating, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            using var document = await ReadJsonAsync(response.Content, 4 * 1024 * 1024, timeout, ct);
            return parse(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException ||
            ex is HttpRequestException { HttpRequestError: HttpRequestError.ConfigurationLimitExceeded })
        {
            throw InvalidResponse(ex, creating, response.StatusCode);
        }
        catch (Exception ex) when (TransportFailure(ex, creating ? CancellationToken.None : ct))
        {
            throw TransportError(ex, creating);
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, bool creating, CancellationToken ct)
    {
        // Cancellation before dispatch is safe. After dispatch even caller cancellation
        // can obscure an accepted create, so the worker must reconcile it.
        ct.ThrowIfCancellationRequested();
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception ex) when (TransportFailure(ex, creating ? CancellationToken.None : ct))
        {
            throw TransportError(ex, creating);
        }
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            var status = response.StatusCode;
            var kind = BatchFailureKind.Rejected;
            if ((int)status >= 500 || status == HttpStatusCode.RequestTimeout)
                kind = creating ? BatchFailureKind.AmbiguousSubmission : BatchFailureKind.Retryable;
            else if (creating && (int)status < 400)
                // A redirect can point at an already created resource.
                kind = BatchFailureKind.AmbiguousSubmission;
            else if (!creating && status == HttpStatusCode.TooManyRequests)
                kind = BatchFailureKind.Retryable;
            var delay = response.Headers.RetryAfter;
            var retryAfter = delay?.Delta ?? (delay?.Date - DateTimeOffset.UtcNow);
            var error = await ReadErrorAsync(response.Content, client.Timeout, ct);
            if (!creating) ct.ThrowIfCancellationRequested();
            throw new BatchProviderException(kind, $"Batch provider returned HTTP {(int)status}.", status,
                retryAfter < TimeSpan.Zero ? TimeSpan.Zero : retryAfter, error)
            {
                RequestId = response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null
            };
        }
    }

    private static async Task<BatchProviderError?> ReadErrorAsync(HttpContent content, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            using var document = await ReadJsonAsync(content, 64 * 1024, timeout, ct);
            return BatchResponseParser.ParseError(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException || TransportFailure(ex, CancellationToken.None))
        {
            // A missing or unreadable diagnostic body must not change the HTTP outcome.
            return null;
        }
    }

    private static bool TransportFailure(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or IOException or TimeoutException || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    private static BatchProviderException TransportError(Exception ex, bool creating) =>
        new(creating ? BatchFailureKind.AmbiguousSubmission : BatchFailureKind.Retryable,
            creating ? "Batch submission outcome is unknown. Reconcile before retrying." : "Batch provider transfer failed.",
            innerException: ex);

    private static BatchProviderException InvalidResponse(Exception ex, bool creating, HttpStatusCode status) =>
        new(creating ? BatchFailureKind.AmbiguousSubmission : BatchFailureKind.InvalidResponse,
            creating ? "The provider may have accepted the batch. Reconcile before retrying." : "Invalid batch provider response.",
            status, innerException: ex);
}
