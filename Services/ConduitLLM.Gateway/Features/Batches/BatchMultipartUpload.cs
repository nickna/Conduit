using ConduitLLM.Configuration.Entities;
using ConduitLLM.Gateway.Services.Batches;

using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Pass the file directly to private storage, regardless of multipart field order.</summary>
internal static class BatchMultipartUpload
{
    internal static async Task<BatchFile> ReadAsync(HttpContext context, BatchFileOptions options,
        IBatchFileService service, int owner, CancellationToken ct)
    {
        var request = context.Request;
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var media) ||
            !media.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            throw new BatchFileException(415, "Expected multipart/form-data.");
        var boundary = HeaderUtilities.RemoveQuotes(media.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 128 || boundary.Any(char.IsControl))
            throw InvalidForm();
        if (request.ContentLength > options.MaxRequestBytes) throw TooLarge();
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = options.MaxRequestBytes;

        var reader = new MultipartReader(boundary, new UploadStream(request.Body, options.MaxRequestBytes));
        bool hasPurpose = false;
        string? fileName = null;

        // Some SDKs send the purpose last. Withhold EOF from the service until the
        // final boundary and all fields have been validated, so it cannot publish early.
        async Task<Stream?> NextFileAsync(CancellationToken token)
        {
            while (await NextSectionAsync(reader, token) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) ||
                    !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
                    throw InvalidForm();
                var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                var filename = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue
                    ? disposition.FileNameStar : disposition.FileName).Value;
                switch (name)
                {
                    case "purpose" when !hasPurpose && filename == null:
                        var value = new byte[6];
                        var count = await new UploadStream(section.Body, 6).ReadAtLeastAsync(value, value.Length, false, token);
                        if (!value.AsSpan(0, count).SequenceEqual("batch"u8))
                            throw new BatchFileException(400, "Only purpose=batch is supported.", "purpose");
                        hasPurpose = true;
                        break;
                    case "file" when fileName == null:
                        fileName = Path.GetFileName(filename?.Replace('\\', '/'));
                        if (string.IsNullOrWhiteSpace(fileName) || fileName is "." or ".." ||
                            fileName.Length > 255 || fileName.Any(char.IsControl))
                            throw new BatchFileException(400, "Supply a valid filename.", "file");
                        return section.Body;
                    default:
                        throw InvalidForm();
                }
            }
            if (!hasPurpose) throw new BatchFileException(400, "Supply purpose=batch.", "purpose");
            return null;
        }

        var body = await NextFileAsync(ct) ?? throw new BatchFileException(400, "Supply one JSONL file.", "file");
        using var input = new UploadStream(body, options.MaxFileBytes, async token => { await NextFileAsync(token); });
        return await service.UploadAsync(owner, fileName!, input, ct);
    }

    private static BatchFileException InvalidForm() =>
        new(400, "Expected a complete multipart upload with one file and one purpose field.");

    private static BatchFileException TooLarge() => new(413, "The upload exceeds the configured limit.", "file");

    private static async Task<MultipartSection?> NextSectionAsync(MultipartReader reader, CancellationToken ct)
    {
        try { return await reader.ReadNextSectionAsync(ct); }
        catch (BadHttpRequestException error) when (error.StatusCode == 413) { throw TooLarge(); }
        catch (Exception error) when (!ct.IsCancellationRequested && error is InvalidDataException or IOException)
        {
            throw InvalidForm();
        }
    }

    /// <summary>Bound both chunked HTTP bodies and individual file sections without buffering.</summary>
    private sealed class UploadStream(Stream source, long remaining, Func<CancellationToken, Task>? finish = null) : Stream
    {
        private bool _finished;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty || _finished) return 0;
            int read;
            try
            {
                read = await source.ReadAsync(buffer, cancellationToken);
            }
            catch (BadHttpRequestException error) when (error.StatusCode == 413) { throw TooLarge(); }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested && error is InvalidDataException or IOException)
            {
                throw InvalidForm();
            }

            if (read > remaining) throw TooLarge();
            remaining -= read;
            if (read == 0)
            {
                if (finish != null) await finish(cancellationToken);
                _finished = true;
            }
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
