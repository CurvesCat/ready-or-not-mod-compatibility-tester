using CUE4Parse.UE4.Pak;
using CUE4Parse.UE4.Versions;

namespace RoNCT.Analysis;

/// <summary>
/// One-shot pak listing: mounts, lists, and disposes. Tests and one-off
/// probes use this; bulk scans should reuse a <see cref="Cue4AnalysisSession"/>
/// so each pak index is read once.
/// </summary>
public sealed class Cue4PakInspector : IPakInspector
{
    private static readonly VersionContainer Versions = new(EGame.GAME_UE5_4);

    public IReadOnlyList<string> ListAssets(string pakPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pakPath);

        using var reader = new PakFileReader(pakPath, Versions);
        reader.Mount(StringComparer.OrdinalIgnoreCase);
        return reader.Files.Keys.ToArray();
    }
}

/// <summary>One-shot file reader; see <see cref="Cue4PakInspector"/> for the reuse caveat.</summary>
public sealed class Cue4PakReader : IPakFileReader
{
    private static readonly VersionContainer Versions = new(EGame.GAME_UE5_4);

    public byte[] ReadFile(string pakPath, string internalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pakPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(internalPath);

        using var reader = new PakFileReader(pakPath, Versions);
        reader.Mount(StringComparer.OrdinalIgnoreCase);
        return reader.Files[internalPath].Read();
    }
}
