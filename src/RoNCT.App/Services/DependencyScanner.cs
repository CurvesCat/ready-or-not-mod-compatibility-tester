using RoNCT.Analysis;
using RoNCT.Core.Analysis;
using RoNCT.Core.Plan;
using RoNCT.Core.Selection;

namespace RoNCT.App.Services;

/// <summary>
/// Full picture of one dependency scan: the raw graph for grouping plus the
/// per-detail tables the analysis panel shows.
/// </summary>
public sealed class DependencyScanGraph
{
    public DependencyScanGraph(
        int paks,
        int parsedAssets,
        IReadOnlyList<DependencyEdge> edges,
        int unresolved,
        IReadOnlyList<DependencyEdgeDetail> edgeDetails,
        IReadOnlyList<UnresolvedReference> unresolvedReferences,
        IReadOnlyList<ParseErrorDetail> parseErrors,
        IReadOnlyList<IReadOnlyList<string>> conflictPairs,
        int conflictCount)
    {
        Paks = paks;
        ParsedAssets = parsedAssets;
        Edges = edges;
        Unresolved = unresolved;
        EdgeDetails = edgeDetails;
        UnresolvedReferences = unresolvedReferences;
        ParseErrors = parseErrors;
        ConflictPairs = conflictPairs;
        ConflictCount = conflictCount;
    }

    public int Paks { get; }
    public int ParsedAssets { get; }
    public IReadOnlyList<DependencyEdge> Edges { get; }
    public int Unresolved { get; }
    public IReadOnlyList<DependencyEdgeDetail> EdgeDetails { get; }
    public IReadOnlyList<UnresolvedReference> UnresolvedReferences { get; }
    public IReadOnlyList<ParseErrorDetail> ParseErrors { get; }
    public IReadOnlyList<IReadOnlyList<string>> ConflictPairs { get; }
    public int ConflictCount { get; }
}

/// <summary>One concrete cross-mod reference behind an aggregated edge.</summary>
public sealed record DependencyEdgeDetail(
    string FromMod,
    string ToMod,
    string AssetPath,
    string Confidence);

/// <summary>
/// A reference into /Game/Mods/ that no scanned mod provides — the usual
/// signature of a required mod missing from the selection.
/// </summary>
public sealed record UnresolvedReference(
    string Mod,
    string Asset,
    string Reference,
    string Reason);

/// <summary>An asset whose import table could not be read; excluded from the graph.</summary>
public sealed record ParseErrorDetail(
    string Mod,
    string Asset,
    string Error);

/// <summary>
/// In-process dependency scan: list pak contents, parse a bounded number of
/// assets per pak (AssetLimitPolicy), and resolve every outbound reference
/// against the provider map. Unreadable paks contribute nothing rather than
/// failing the scan; results are ordered and deterministic.
/// </summary>
public static class DependencyScanner
{
    /// <summary>Runs the scan; cancellation is checked per pak and per asset.</summary>
    public static Task<DependencyScanGraph> ScanGraphAsync(
        IReadOnlyList<ModItem> mods,
        int assetLimit = AssetLimitPolicy.Default,
        CancellationToken cancellationToken = default)
    {
        var assetCap = AssetLimitPolicy.Resolve(assetLimit);
        using var session = new Cue4AnalysisSession();
        var parser = new Cue4AssetParser();

        var inventories = new List<PakInventory>();
        foreach (var mod in mods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var assets = session.ListAssets(mod.FilePath);
                inventories.Add(new PakInventory(mod.FilePath, mod.FileName, assets));
            }
            catch
            {
                // An unreadable pak contributes nothing to the graph.
            }
        }

        var providerMap = ProviderMap.Build(inventories);
        var conflicts = StaticConflictAnalyzer.Analyze(
            inventories,
            (pakPath, internalPath) => ReadBytesSafe(session, pakPath, internalPath));
        var conflictPairs = conflicts
            .Where(conflict => conflict.Kind == StaticConflictKind.Overwrite)
            .Select(conflict => (IReadOnlyList<string>)conflict.Providers
                .Select(provider => provider.PakName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .ToArray())
            .ToArray();

        var edges = new HashSet<(string From, string To)>();
        var edgeDetails = new HashSet<(string From, string To, string Asset, string Confidence)>();
        var unresolved = 0;
        var unresolvedReferences = new List<UnresolvedReference>();
        var parseErrors = new List<ParseErrorDetail>();
        var parsedAssets = 0;

        foreach (var inventory in inventories)
        {
            var stems = UePaths.UAssetStems(inventory.InternalPaths)
                .Take(assetCap)
                .ToArray();

            foreach (var stem in stems)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var uassetBytes = ReadBytesSafe(session, inventory.PakPath, stem + ".uasset");
                if (uassetBytes.Length == 0)
                {
                    continue;
                }

                byte[]? uexpBytes = null;
                if (inventory.InternalPaths.Contains(
                        stem + ".uexp", StringComparer.OrdinalIgnoreCase))
                {
                    uexpBytes = ReadBytesSafe(session, inventory.PakPath, stem + ".uexp");
                    if (uexpBytes.Length == 0)
                    {
                        uexpBytes = null;
                    }
                }

                AssetImports? imports;
                try
                {
                    imports = parser.Parse(uassetBytes, uexpBytes);
                }
                catch (Exception exc)
                {
                    parseErrors.Add(new ParseErrorDetail(
                        inventory.FileName, stem + ".uasset", exc.Message));
                    continue;
                }
                if (imports is null)
                {
                    continue;
                }

                parsedAssets++;
                foreach (var reference in imports.ImportNames.Concat(imports.SoftReferences))
                {
                    var (mod, confidence) = ProviderMap.MatchReference(
                        reference, providerMap, inventory.FileName);
                    if (mod is not null)
                    {
                        edges.Add(
                            (inventory.FileName.ToLowerInvariant(),
                             mod.ToLowerInvariant()));
                        edgeDetails.Add(
                            (inventory.FileName, mod, stem + ".uasset", confidence));
                    }
                    else if (reference.StartsWith("/Game/Mods/", StringComparison.Ordinal))
                    {
                        unresolved++;
                        unresolvedReferences.Add(new UnresolvedReference(
                            inventory.FileName,
                            stem + ".uasset",
                            reference,
                            "not_provided_by_scanned_mods"));
                    }
                }
            }
        }

        return Task.FromResult(new DependencyScanGraph(
            inventories.Count,
            parsedAssets,
            edges.Select(edge => new DependencyEdge(edge.From, edge.To)).ToArray(),
            unresolved,
            edgeDetails
                .Select(edge => new DependencyEdgeDetail(
                    edge.From, edge.To, edge.Asset, edge.Confidence))
                .ToArray(),
            unresolvedReferences,
            parseErrors,
            conflictPairs,
            conflicts.Count));
    }

    private static byte[] ReadBytesSafe(
        Cue4AnalysisSession session, string pakPath, string internalPath)
    {
        try
        {
            return session.ReadFile(pakPath, internalPath);
        }
        catch
        {
            return Array.Empty<byte>();
        }
    }
}
