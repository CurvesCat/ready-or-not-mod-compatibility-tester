namespace RoNCT.Analysis;

/// <summary>Lists the mount-internal paths contained in a .pak.</summary>
public interface IPakInspector
{
    IReadOnlyList<string> ListAssets(string pakPath);
}

/// <summary>Reads one file out of a .pak by its mount-internal path.</summary>
public interface IPakFileReader
{
    byte[] ReadFile(string pakPath, string internalPath);
}

/// <summary>Extracts the reference set of a cooked .uasset.</summary>
public interface IAssetParser
{
    AssetImports Parse(byte[] uasset, byte[]? uexp);
}

/// <summary>
/// Outbound references of one cooked asset, already filtered to
/// mount-qualified paths ("/Game/...", plugin mounts).
/// </summary>
/// <param name="ImportNames">
/// Hard references: the package-import entries of the cooked linkers, i.e.
/// packages this asset needs at load time.
/// </param>
/// <param name="SoftReferences">
/// Soft object paths: referenced lazily; absent for assets built entirely
/// from hard references, so an empty list is not by itself suspicious.
/// </param>
public sealed record AssetImports(
    IReadOnlyList<string> ImportNames,
    IReadOnlyList<string> SoftReferences);
