using System.Diagnostics;
using System.Net;
using System.Text.Json;

using ConduitLLM.Core.Interfaces;
using ConduitLLM.Providers.Common.Models;

namespace ConduitLLM.Providers.MiniMax
{
    public partial class MiniMaxClient
    {
        /// <inheritdoc />
        public override Task<List<ExtendedModelInfo>> GetModelsAsync(
            string? apiKey = null,
            CancellationToken cancellationToken = default) =>
            ExecuteApiRequestAsync(() => ListModelsAsync(apiKey, _baseUrl, cancellationToken),
                "GetModels", cancellationToken);

        // The authenticated list endpoint works without submitting a billable completion.
        // https://platform.minimax.io/docs/api-reference/models/openai/list-models
        private async Task<List<ExtendedModelInfo>> ListModelsAsync(
            string? apiKey, string baseUrl, CancellationToken cancellationToken)
        {
            using var httpClient = CreateHttpClient(apiKey);
            using var request = new HttpRequestMessage(HttpMethod.Get, GetHealthCheckUrl(baseUrl));
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await httpClient.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _) ||
                (root.TryGetProperty("base_resp", out var status) &&
                    (status.ValueKind != JsonValueKind.Object ||
                     !status.TryGetProperty("status_code", out var code) ||
                     code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var value) || value != 0)) ||
                !root.TryGetProperty("object", out var kind) || kind.ValueKind != JsonValueKind.String ||
                !kind.ValueEquals("list") ||
                !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("MiniMax did not return a model list.");
            }

            var models = new List<ExtendedModelInfo>();
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) ||
                    id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()))
                {
                    throw new JsonException("Invalid MiniMax model identifier.");
                }

                var modelId = id.GetString()!;
                var model = ExtendedModelInfo.Create(modelId, ProviderName, modelId);
                if (item.TryGetProperty("owned_by", out var owner) && owner.ValueKind == JsonValueKind.String)
                {
                    model.OwnedBy = owner.GetString()!;
                }
                models.Add(model);
            }

            return models;
        }

        /// <inheritdoc />
        public override async Task<AuthenticationResult> VerifyAuthenticationAsync(
            string? apiKey = null,
            string? baseUrl = null,
            CancellationToken cancellationToken = default)
        {
            var key = string.IsNullOrWhiteSpace(apiKey) ? PrimaryKeyCredential.ApiKey : apiKey;
            if (string.IsNullOrWhiteSpace(key))
            {
                return AuthenticationResult.Failure("API key is required", "No MiniMax API key provided.");
            }

            try
            {
                var start = Stopwatch.GetTimestamp();
                await ListModelsAsync(key, string.IsNullOrWhiteSpace(baseUrl) ? _baseUrl : baseUrl, cancellationToken);
                return AuthenticationResult.Success("Authentication successful", Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return AuthenticationResult.Failure("Invalid API key", "MiniMax rejected the provided API key.");
            }
            catch (HttpRequestException)
            {
                return AuthenticationResult.Failure("Request failed", "Could not retrieve the MiniMax model list.");
            }
            catch (JsonException)
            {
                return AuthenticationResult.Failure("Invalid response", "Unexpected MiniMax model list response.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return AuthenticationResult.Failure("Request timeout", "MiniMax authentication timed out.");
            }
        }
    }
}
