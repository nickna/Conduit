using System.Buffers;
using System.Net;
using System.Net.Http.Headers;

namespace ConduitLLM.Providers.Batches;

/// <summary>Send an upload or create body at most once. The caller retains ownership of the input.</summary>
internal sealed class BatchRequestContent : HttpContent
{
    private readonly Stream _input;
    private readonly long _length;
    private int _started;

    internal BatchRequestContent(Stream input, long length, string mediaType)
    {
        _input = input;
        _length = length;
        Headers.ContentType = new MediaTypeHeaderValue(mediaType);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _length;
        return true;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("A batch request cannot be replayed.");

        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var remaining = _length;
            while (remaining > 0)
            {
                var read = await _input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length)), cancellationToken);
                if (read == 0) throw new InvalidDataException("Batch input ended before its declared length.");
                await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                remaining -= read;
            }

            if (await _input.ReadAsync(buffer.AsMemory(0, 1), cancellationToken) != 0)
                throw new InvalidDataException("Batch input exceeds its declared length.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
