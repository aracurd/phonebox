using System.Text;
using ZstdSharp;

namespace PhoneBox.Agent;

/// <summary>
/// Reads one zstd frame out of a DSH session log. DSH appends a frame per flush, so the newest events are at the end:
/// a log too large to read whole can still be read from its last frame, which is what keeps a big session's state and
/// conversation current instead of reporting whatever the beginning said.
/// </summary>
internal static class DshZstd
{
    /// <summary>The zstd frame magic, in the order the bytes appear in a file.</summary>
    private static readonly byte[] Magic = [0x28, 0xB5, 0x2F, 0xFD];

    /// <summary>How much decompressed text one read keeps; a session log's events are far smaller.</summary>
    internal const int MaxChars = 8 * 1024 * 1024;

    /// <summary>
    /// Decompress from <paramref name="offset"/> (a frame boundary) to the end of the file, keeping at most
    /// <paramref name="maxChars"/> characters. A frame still being written throws, as a truncated stream does.
    /// <paramref name="limitReached"/> says the byte buffer filled, so there may be more text: a decoded string
    /// can be shorter than the buffer when it contains multi-byte characters and is not a reliable limit test.
    /// </summary>
    internal static string Read(FileStream file, long offset, int maxChars, out bool limitReached)
    {
        file.Position = offset;
        using var zstd = new DecompressionStream(file);
        var buffer = new byte[maxChars];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = zstd.Read(buffer, total, buffer.Length - total)) > 0) total += read;
        // Reading until the buffer is full does not prove there is more; one more byte does. If it exists,
        // the caller must use the tail so the bytes after the cut are not mistaken for the end of the log.
        limitReached = total == buffer.Length;
        if (limitReached)
        {
            var extra = new byte[1];
            limitReached = zstd.Read(extra, 0, 1) > 0;
        }
        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    /// <summary>
    /// Decompress from <paramref name="offset"/> to the end of the file and keep only the last
    /// <paramref name="maxChars"/> characters: the newest events, for a log whose decoded text is larger than the cap.
    /// The stream is walked once with a ring buffer, so the memory stays bounded whatever the log size.
    /// </summary>
    internal static string ReadLast(FileStream file, long offset, int maxChars = MaxChars)
    {
        file.Position = offset;
        using var zstd = new DecompressionStream(file);
        var ring = new byte[maxChars];
        var chunk = new byte[64 * 1024];
        long total = 0;
        int read;
        while ((read = zstd.Read(chunk, 0, chunk.Length)) > 0)
        {
            for (var i = 0; i < read; i++) ring[(total + i) % maxChars] = chunk[i];
            total += read;
        }
        var len = (int)Math.Min(total, maxChars);
        var start = (int)((total - len) % maxChars);
        var buffer = new byte[len];
        if (start + len <= maxChars) Buffer.BlockCopy(ring, start, buffer, 0, len);
        else
        {
            var first = maxChars - start;
            Buffer.BlockCopy(ring, start, buffer, 0, first);
            Buffer.BlockCopy(ring, 0, buffer, first, len - first);
        }
        return Encoding.UTF8.GetString(buffer);
    }

    /// <summary>
    /// Decompress from <paramref name="offset"/> and yield one line at a time, keeping at most
    /// <paramref name="maxLineChars"/> characters of a line. A longer line is skipped rather than allocated:
    /// the log is only tens of kilobytes in practice, and this keeps a damaged or hostile one bounded.
    /// </summary>
    internal static IEnumerable<string> ReadLines(FileStream file, long offset, int maxLineChars = 4 * 1024 * 1024)
    {
        file.Position = offset;
        using var zstd = new DecompressionStream(file);
        using var reader = new StreamReader(zstd, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 64 * 1024);
        var line = new StringBuilder();
        var buffer = new char[64 * 1024];
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                var ch = buffer[i];
                if (ch == '\n')
                {
                    if (line.Length <= maxLineChars) yield return line.ToString();
                    line.Clear();
                }
                else if (ch != '\r' && line.Length <= maxLineChars) line.Append(ch);
            }
        }
        if (line.Length > 0 && line.Length <= maxLineChars) yield return line.ToString();
    }

    /// <summary>The first frame boundary at or after <paramref name="from"/>, or -1 when the window has none.</summary>
    internal static long FrameStartAtOrAfter(FileStream file, long from)
    {
        if (from < 0) from = 0;
        file.Position = from;
        var window = new byte[Math.Min(4 * 1024 * 1024, Math.Max(4, file.Length - from))];
        var got = 0;
        int n;
        while (got < window.Length && (n = file.Read(window, got, window.Length - got)) > 0) got += n;
        for (var i = 0; i + Magic.Length <= got; i++)
        {
            var match = true;
            for (var j = 0; j < Magic.Length; j++)
                if (window[i + j] != Magic[j]) { match = false; break; }
            if (match && IsFrameAt(file, from + i)) return from + i;
        }
        return -1;
    }

    /// <summary>A four-byte magic can occur inside another frame's compressed payload; only a frame start is usable.</summary>
    private static bool IsFrameAt(FileStream file, long offset)
    {
        try
        {
            file.Position = offset;
            using var zstd = new DecompressionStream(file);
            var probe = new byte[1];
            return zstd.Read(probe, 0, 1) > 0;
        }
        catch { return false; }
    }
}
