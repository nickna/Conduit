using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace ConduitLLM.Core.Middleware
{
    /// <summary>
    /// A pass-through stream wrapper that counts bytes written without buffering.
    /// Used by HTTP metrics middleware to measure response size without the memory
    /// overhead of copying the entire response into a MemoryStream.
    /// Critical for streaming responses (SSE chat completions) where buffering
    /// would prevent chunks from being sent incrementally.
    /// </summary>
    public sealed class CountingStream : Stream
    {
        private readonly Stream _inner;

        public CountingStream(Stream inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        /// <summary>
        /// Gets the total number of bytes written to the stream.
        /// </summary>
        public long BytesWritten { get; private set; }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            _inner.Write(buffer, offset, count);
            BytesWritten += count;
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await _inner.WriteAsync(buffer, offset, count, cancellationToken);
            BytesWritten += count;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _inner.WriteAsync(buffer, cancellationToken);
            BytesWritten += buffer.Length;
        }

        /// <summary>
        /// Writes and counts a frame, and reports whether the transport already flushed it.
        /// The caller must flush the current response body if this returns false.
        /// </summary>
        public async ValueTask<bool> WriteWithFlushStatusAsync(ReadOnlyMemory<byte> buffer,
            IHttpResponseBodyFeature? responseBody, CancellationToken cancellationToken)
        {
            // Only the default response.Body setter's wrapper over the original Kestrel
            // stream exposes the same write through its prior feature's pipe.
            if (responseBody is StreamResponseBodyFeature { PriorFeature: { } transport } wrapper &&
                wrapper.GetType() == typeof(StreamResponseBodyFeature) && ReferenceEquals(wrapper.Stream, this) &&
                transport.GetType().Assembly == typeof(KestrelServer).Assembly &&
                _inner.GetType().Assembly == typeof(KestrelServer).Assembly &&
                ReferenceEquals(transport.Stream, _inner))
            {
                var result = await transport.Writer.WriteAsync(buffer, cancellationToken);
                BytesWritten += buffer.Length;
                return !result.IsCanceled && !result.IsCompleted;
            }

            await WriteAsync(buffer, cancellationToken);
            return false;
        }
    }
}
