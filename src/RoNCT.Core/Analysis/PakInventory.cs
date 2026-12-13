namespace RoNCT.Core.Analysis;

/// <summary>
/// The internal file listing of one scanned pak, keyed for analysis.
/// </summary>
/// <param name="PakPath">Absolute path of the .pak on disk.</param>
/// <param name="FileName">File name; the identity used across the plan and reports.</param>
/// <param name="InternalPaths">All mount-internal paths the pak contains.</param>
public sealed class PakInventory
{
    public PakInventory(string pakPath, string fileName, IReadOnlyList<string> internalPaths)
    {
        PakPath = pakPath;
        FileName = fileName;
        InternalPaths = internalPaths;
    }

    public string PakPath { get; }
    public string FileName { get; }
    public IReadOnlyList<string> InternalPaths { get; }
}
