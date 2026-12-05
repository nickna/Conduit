using System.Buffers;
using System.Runtime.CompilerServices;

namespace ConduitLLM.Core.Utilities;

public readonly record struct BatchJsonLine(int Number, ReadOnlyMemory<byte> Bytes, long EndOffset);

/// <summary>Splits forward-only batch streams without buffering an unbounded or unterminated line.</summary>
public static class BatchJsonLines
{
    /// <summary>
    /// Bytes are borrowed until the next iteration. EndOffset counts all original bytes,
    /// including delimiters. The caller retains ownership of the stream.
    /// </summary>
    public static async IAsyncEnumerable<BatchJsonLine> ReadAsync(
        Stream stream, int maxLineBytes, Func<int, Exception> lineTooLong,
        [EnumeratorCancellation] CancellationToken cancellationToken = default, Action<int>? skipOversize = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLineBytes);
        var buffer = new byte[16 * 1024];
        var line = new ArrayBufferWriter<byte>();
        int number = 1;
        long offset = 0;
        bool skipping = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            int start = 0;
            while (start < read)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int newline = Array.IndexOf(buffer, (byte)'\n', start, read - start);
                int length = (newline < 0 ? read : newline) - start;
                if (!skipping && length > maxLineBytes - line.WrittenCount)
                {
                    if (skipOversize is null) throw lineTooLong(number);
                    skipOversize(number);
                    skipping = true;
                    line.ResetWrittenCount();
                }
                if (!skipping) line.Write(buffer.AsSpan(start, length));
                offset += length;
                if (newline < 0) break;
                offset++; // Include the LF in the original file offset.
                if (!skipping) yield return new(number, line.WrittenMemory, offset);
                skipping = false;
                number++;
                line.ResetWrittenCount();
                start = newline + 1;
            }
        }
        if (line.WrittenCount > 0)
            yield return new(number, line.WrittenMemory, offset);
    }
}
