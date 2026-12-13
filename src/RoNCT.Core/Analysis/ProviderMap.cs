namespace RoNCT.Core.Analysis;

/// <summary>
/// Maps every mount-qualified asset path to the mods whose paks provide it.
/// This is the lookup used to turn an asset reference found inside one mod's
/// package into a cross-mod dependency edge.
/// </summary>
public static class ProviderMap
{
    /// <summary>
    /// Builds the provider table from scanned pak inventories. Keys are
    /// normalised through <see cref="UePaths.ToGamePath"/> so they share the
    /// reference form; a path provided by several mods lists all providers,
    /// first scan order wins.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Build(
        IEnumerable<PakInventory> inventories)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var inventory in inventories)
        {
            foreach (var stem in UePaths.UAssetStems(inventory.InternalPaths))
            {
                var gamePath = UePaths.ToGamePath(stem + ".uasset");
                if (!map.TryGetValue(gamePath, out var owners))
                {
                    owners = new List<string>();
                    map[gamePath] = owners;
                }
                if (!owners.Contains(inventory.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    owners.Add(inventory.FileName);
                }
            }
        }
        return map.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value,
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves one asset reference to the mod (other than the asker itself)
    /// that provides it. Handles the two cooked-reference shapes: a bare
    /// package path and a package path with an object suffix
    /// (<c>Path.Object</c> / <c>Path:Object</c> / blueprint class
    /// <c>Path_C</c>). Returns confidence "high" for an exact package match,
    /// "medium" for a suffix-resolved match, and null when no scanned mod
    /// provides the path (engine content, base game, or a missing mod).
    /// </summary>
    public static (string? ModName, string Confidence) MatchReference(
        string reference,
        IReadOnlyDictionary<string, IReadOnlyList<string>> providerMap,
        string currentMod)
    {
        var trimmed = reference.Trim();
        // Keys in providerMap are mount-qualified ("/Game/...", "/<Plugin>/...");
        // accept any mount-qualified reference so both sides line up.
        if (!trimmed.StartsWith("/", StringComparison.Ordinal))
        {
            return (null, string.Empty);
        }

        var refWithoutObject = trimmed.Contains(':')
            ? trimmed.Split(':', 2)[0]
            : trimmed;

        var candidates = new List<string>();
        string? exact = null;
        foreach (var providerPath in providerMap.Keys)
        {
            if (string.Equals(refWithoutObject, providerPath, StringComparison.OrdinalIgnoreCase))
            {
                exact = providerPath;
                break;
            }
            if (refWithoutObject.StartsWith(providerPath + ".", StringComparison.OrdinalIgnoreCase) ||
                refWithoutObject.StartsWith(providerPath + "_C", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(providerPath);
            }
        }
        if (exact is not null)
        {
            candidates.Add(exact);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (!providerMap.TryGetValue(candidate, out var mods))
            {
                continue;
            }
            foreach (var modName in mods)
            {
                if (string.Equals(modName, currentMod, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var key = candidate + "|" + modName;
                if (!seen.Add(key))
                {
                    continue;
                }
                var confidence =
                    string.Equals(candidate, refWithoutObject, StringComparison.OrdinalIgnoreCase)
                        ? "high"
                        : "medium";
                return (modName, confidence);
            }
        }
        return (null, string.Empty);
    }
}
