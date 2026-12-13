using System.Text;
using RoNCT.Core.Detection;
using Xunit;

namespace RoNCT.Tests.Detection;

public sealed class LogTailerTests : IDisposable
{
    private static readonly string[] Fatal = { "fatal error", "the application crashed" };
    private static readonly string[] Menu = { "l_mainmenu" };

    private readonly string _path = Path.Combine(
        Path.GetTempPath(), $"ronct-logtailer-{Guid.NewGuid():N}.log");

    public void Dispose()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    private void Append(string text) => File.AppendAllText(_path, text, new UTF8Encoding(false));

    [Fact]
    public void Utf8_MarkerInSecondChunk_IsDetected()
    {
        var tailer = new LogTailer();
        Append("line one\n");
        Assert.False(tailer.Scan(_path, Fatal, Menu).Menu);
        File.AppendAllText(_path, "reached l_mainmenu now\n", new UTF8Encoding(false));
        Assert.True(tailer.Scan(_path, Fatal, Menu).Menu);
    }

    [Fact]
    public void Utf8_MarkerSplitAcrossChunks_IsDetectedViaOverlap()
    {
        var tailer = new LogTailer();
        Append("booting... the application");
        Assert.Null(tailer.Scan(_path, Fatal, Menu).Fatal);
        Append(" crashed hard");
        Assert.NotNull(tailer.Scan(_path, Fatal, Menu).Fatal);
    }

    [Fact]
    public void Utf8_PartialLine_MergesIntoTail()
    {
        var tailer = new LogTailer();
        Append("first half");
        tailer.Scan(_path, Fatal, Menu);
        Assert.Single(tailer.Tail);
        Append(" of the line\n");
        tailer.Scan(_path, Fatal, Menu);
        Assert.Equal("first half of the line", tailer.Tail[0]);
    }

    [Fact]
    public void Utf16_SplitCharacterBoundary_KeepsDecodingAligned()
    {
        var tailer = new LogTailer();
        var preamble = Encoding.Unicode.GetBytes("start of log\n");
        File.WriteAllBytes(_path,
            [(byte)0xFF, (byte)0xFE, .. preamble]);
        tailer.Scan(_path, Fatal, Menu);

        var markerLine = Encoding.Unicode.GetBytes("boom fatal error here\n");
        // Feed the marker line one byte at a time; a split code unit must not
        // desynchronize later decoding.
        foreach (var b in markerLine[..^2])
        {
            using (var fs = new FileStream(_path, FileMode.Append))
            {
                fs.WriteByte(b);
            }
            tailer.Scan(_path, Fatal, Menu);
        }
        using (var fs = new FileStream(_path, FileMode.Append))
        {
            fs.Write(markerLine[^2..]);
        }
        var result = tailer.Scan(_path, Fatal, Menu);
        Assert.NotNull(result.Fatal);
    }

    [Fact]
    public void Utf16_Bom_IsStrippedFromFirstLine()
    {
        var tailer = new LogTailer();
        var bytes = new List<byte> { 0xFF, 0xFE };
        bytes.AddRange(Encoding.Unicode.GetBytes("hello world\n"));
        File.WriteAllBytes(_path, bytes.ToArray());
        tailer.Scan(_path, Fatal, Menu);
        Assert.Equal("hello world", Assert.Single(tailer.Tail));
    }

    [Fact]
    public void TailLimit_IsRespected()
    {
        var tailer = new LogTailer();
        for (var i = 0; i < 40; i++)
        {
            Append($"line {i}\n");
            tailer.Scan(_path, Fatal, Menu, tailLimit: 10);
        }
        Assert.Equal(10, tailer.Tail.Count);
        Assert.Equal("line 39", tailer.Tail[^1]);
    }

    [Fact]
    public void Reset_ClearsAccumulatedState()
    {
        var tailer = new LogTailer();
        Append("old content fatal error\n");
        tailer.Scan(_path, Fatal, Menu);
        tailer.Reset();
        Assert.Empty(tailer.Tail);
        File.Delete(_path);
        Append("fresh l_mainmenu\n");
        Assert.True(tailer.Scan(_path, Fatal, Menu).Menu);
    }
}
