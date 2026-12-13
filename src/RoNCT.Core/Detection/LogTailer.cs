namespace RoNCT.Core.Detection;

public sealed record LogScanResult(string? Fatal, bool Menu);

/// <summary>
/// Incrementally tails a log file the game keeps appending to.
///
/// <para>
/// The previous implementation re-read the whole file every poll; this one
/// seeks to the consumed offset and reads only new bytes.
/// </para>
///
/// <para>Two hazards come with byte-level tailing of UTF-16 logs and both are
/// handled here: a read boundary can land between the two bytes of one
/// character (the tail byte stays unconsumed until the next read), and a
/// marker can straddle two reads (a small text overlap is carried into the
/// next scan).</para>
/// </summary>
public sealed class LogTailer
{
    private const int OverlapChars = 64;

    private readonly List<string> _tail = new();
    private long _consumed;
    private bool _utf16;
    private bool _bigEndian;
    private bool _endsWithNewline = true;
    private string _overlap = string.Empty;

    public IReadOnlyList<string> Tail => _tail;

    public void Reset()
    {
        _tail.Clear();
        _consumed = 0;
        _utf16 = false;
        _bigEndian = false;
        _endsWithNewline = true;
        _overlap = string.Empty;
    }

    public LogScanResult Scan(
        string logPath,
        IReadOnlyList<string> fatalMarkers,
        IReadOnlyList<string> menuMarkers,
        int tailLimit = 25)
    {
        byte[]? data = TryReadNewBytes(logPath);
        if (data is null || data.Length == 0)
        {
            return new LogScanResult(null, false);
        }

        var text = Decode(data);
        AppendLines(text, tailLimit);

        var combined = _overlap + text;
        _overlap = combined.Length > OverlapChars
            ? combined[^OverlapChars..]
            : combined;

        var lowered = combined.ToLowerInvariant();
        string? fatal = null;
        foreach (var marker in fatalMarkers)
        {
            var idx = lowered.IndexOf(marker, StringComparison.Ordinal);
            if (idx >= 0)
            {
                var start = Math.Max(0, idx - 200);
                var end = Math.Min(combined.Length, idx + 400);
                fatal = combined[start..end].Trim();
                break;
            }
        }
        var menu = menuMarkers.Any(marker => lowered.Contains(marker, StringComparison.Ordinal));
        return new LogScanResult(fatal, menu);
    }

    private byte[]? TryReadNewBytes(string logPath)
    {
        try
        {
            if (!File.Exists(logPath))
            {
                return null;
            }
            using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var available = fs.Length - _consumed;
            if (available <= 0)
            {
                return null;
            }

            // Before the encoding is known, read everything; once UTF-16 is
            // detected, never consume an odd number of bytes.
            var take = _utf16 ? available & ~1L : available;
            if (take == 0)
            {
                return null;
            }

            fs.Seek(_consumed, SeekOrigin.Begin);
            var buffer = new byte[take];
            fs.ReadExactly(buffer, 0, buffer.Length);

            if (_consumed == 0)
            {
                StripBom(ref buffer);
                if (_utf16 && buffer.Length % 2 != 0)
                {
                    buffer = buffer[..^1];
                }
            }
            _consumed += buffer.Length;
            return buffer.Length == 0 ? null : buffer;
        }
        catch
        {
            return null;
        }
    }

    private void StripBom(ref byte[] buffer)
    {
        if (buffer.Length >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
        {
            _utf16 = true;
            buffer = buffer[2..];
        }
        else if (buffer.Length >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
        {
            _utf16 = true;
            _bigEndian = true;
            buffer = buffer[2..];
        }
    }

    private string Decode(byte[] data) =>
        _utf16
            ? _bigEndian
                ? System.Text.Encoding.BigEndianUnicode.GetString(data)
                : System.Text.Encoding.Unicode.GetString(data)
            : System.Text.Encoding.UTF8.GetString(data);

    private void AppendLines(string text, int tailLimit)
    {
        if (text.Length == 0)
        {
            return;
        }

        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        if (lines.Count > 0 && text.EndsWith('\n') && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        if (!_endsWithNewline && _tail.Count > 0 && lines.Count > 0)
        {
            _tail[^1] += lines[0];
            lines.RemoveAt(0);
        }
        _tail.AddRange(lines);
        _endsWithNewline = text.EndsWith('\n');
        if (_tail.Count > tailLimit)
        {
            _tail.RemoveRange(0, _tail.Count - tailLimit);
        }
    }
}
