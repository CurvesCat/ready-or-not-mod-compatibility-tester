using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Readers;
using CUE4Parse.UE4.Versions;
using RoNCT.Core.Analysis;

namespace RoNCT.Analysis;

/// <summary>
/// Reads the reference set of a cooked .uasset with CUE4Parse, in-process.
/// Only the linkers are parsed (lazy serialisation): exports are never
/// objectified, so a parse costs one header read rather than a full asset
/// load and needs no game type mappings.
/// </summary>
public sealed class Cue4AssetParser : IAssetParser
{
    private static readonly VersionContainer Versions = new(EGame.GAME_UE5_4);
    private static readonly DefaultFileProvider Provider = CreateProvider();

    public AssetImports Parse(byte[] uasset, byte[]? uexp)
    {
        ArgumentNullException.ThrowIfNull(uasset);

        using var archive = new FByteArchive("asset.uasset", uasset, Versions);
        var package = new Package(
            archive,
            (FArchive?)null,
            (FArchive?)null,
            (FArchive?)null,
            Provider,
            useLazySerialization: true);

        // UE5 cooked packages record referenced packages as import entries
        // whose class is CoreUObject's "Package"; their ObjectName is the
        // full mount path ("/Game/...", "/<Plugin>/..."). Some builds also
        // carry the path in PackageName. Object-level imports (mesh,
        // particle system, ...) hang off those package imports via
        // OuterIndex and add nothing new for cross-mod matching.
        var names = package.ImportMap
            .SelectMany(FullImportPaths)
            .Where(UePaths.IsGameReference)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var soft = package.SoftObjectPaths
            .Select(path => path.ToString())
            .Where(UePaths.IsGameReference)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new AssetImports(names, soft);
    }

    private static IEnumerable<string> FullImportPaths(CUE4Parse.UE4.Objects.UObject.FObjectImport import)
    {
        if (string.Equals(import.ClassName.Text, "Package", StringComparison.Ordinal))
        {
            yield return import.ObjectName.Text;
        }
        var packageName = import.PackageName.Text;
        if (!string.IsNullOrEmpty(packageName) &&
            !string.Equals(packageName, "None", StringComparison.Ordinal) &&
            packageName.StartsWith("/", StringComparison.Ordinal))
        {
            yield return packageName;
        }
    }

    private static DefaultFileProvider CreateProvider()
    {
        // The directory is never initialised. CUE4Parse only needs a
        // non-null IFileProvider with mappings for the cooked-package
        // CanDeserialize check; exports stay lazy and are never serialised.
        var provider = new DefaultFileProvider(
            Path.GetTempPath(), SearchOption.TopDirectoryOnly, Versions);
        provider.MappingsContainer = new EmptyMappingsProvider();
        return provider;
    }

    private sealed class EmptyMappingsProvider : ITypeMappingsProvider
    {
        private static readonly TypeMappings EmptyMappings = new();

        public TypeMappings? MappingsForGame => EmptyMappings;

        public void Load(string path, StringComparer? comparer = null) { }

        public void Load(byte[] bytes, StringComparer? comparer = null) { }

        public void Reload() { }
    }
}
