namespace RoNCT.Core.Analysis;

/// <summary>
/// Normalises cooked-asset paths between the two forms they appear in:
/// pak-internal mount paths (e.g. "ReadyOrNot/Content/Mods/X/Y.uasset" or
/// "ReadyOrNot/Plugins/Foo/Content/Bar.uasset") and object references inside
/// .uasset imports (e.g. "/Game/Mods/X/Y" or "/Foo/Bar"). Provider keys and
/// incoming references are mapped through the same rules so they line up.
/// </summary>
public static class UePaths
{
    public const string ProjectFolder = "ReadyOrNot";

    private static readonly string[] AssetSuffixes = { ".uasset", ".uexp", ".ubulk", ".uptnl" };

    public static string ToGamePath(string pakPath)
    {
        var normalized = pakPath.Replace('\\', '/').TrimStart('/');

        // "ReadyOrNot/..." — strip the project folder that prefixes every
        // mount inside the game's paks.
        var prefix = ProjectFolder + "/";
        if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[prefix.Length..];
        }

        // "Content/..." is the /Game mount.
        if (normalized.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))
        {
            return "/Game/" + StripAssetSuffix(normalized["Content/".Length..]);
        }

        // "Plugins/<Name>/Content/..." is mounted at "/<Name>/".
        if (normalized.StartsWith("Plugins/", StringComparison.OrdinalIgnoreCase))
        {
            var rest = normalized["Plugins/".Length..];
            var slash = rest.IndexOf('/');
            if (slash > 0)
            {
                var pluginName = rest[..slash];
                var tail = rest[(slash + 1)..];
                if (tail.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))
                {
                    tail = tail["Content/".Length..];
                }
                return "/" + pluginName + "/" + StripAssetSuffix(tail);
            }
        }

        return "/" + StripAssetSuffix(normalized);
    }

    public static IEnumerable<string> UAssetStems(IEnumerable<string> internalPaths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in internalPaths)
        {
            if (path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            {
                set.Add(path[..^".uasset".Length]);
            }
        }
        return set.OrderBy(stem => stem, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True for mount-qualified asset references. Script class references
    /// ("/Script/...") and engine content ("/Engine/...") never have a
    /// provider pak, so they are excluded.
    /// </summary>
    public static bool IsGameReference(string reference) =>
        reference.StartsWith("/", StringComparison.Ordinal) &&
        !reference.StartsWith("/Script", StringComparison.Ordinal) &&
        !reference.StartsWith("/Engine", StringComparison.Ordinal);

    private static string StripAssetSuffix(string path)
    {
        foreach (var suffix in AssetSuffixes)
        {
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return path[..^suffix.Length];
            }
        }
        return path;
    }
}
