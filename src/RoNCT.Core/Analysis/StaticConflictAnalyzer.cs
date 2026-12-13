using System.Security.Cryptography;
using System.Text;

namespace RoNCT.Core.Analysis;

/// <summary>
/// How two paks that contain the same internal path differ.
/// </summary>
public enum StaticConflictKind
{
    /// <summary>All readable copies are byte-identical; mounting order decides, harmless in practice.</summary>
    Duplicate,
    /// <summary>Copies differ by content; the last-mounted pak silently wins, so the mods must not be tested together.</summary>
    Overwrite,
    /// <summary>At least one copy could not be read; the relationship is unverified.</summary>
    Unknown,
}

/// <summary>One pak contributing content at a shared internal path.</summary>
/// <param name="PakName">File name of the contributing mod pak.</param>
/// <param name="Sha256">Content hash, or null when the entry was unreadable.</param>
public sealed record ConflictProvider(string PakName, string? Sha256);

/// <summary>
/// A path inside the pak set that more than one mod provides.
/// </summary>
/// <param name="InternalPath">Pak-internal path shared by the providers.</param>
/// <param name="Kind">Whether the providers are identical, diverging, or unverifiable.</param>
/// <param name="Providers">Every pak that carries this path.</param>
public sealed record StaticConflict(
    string InternalPath,
    StaticConflictKind Kind,
    IReadOnlyList<ConflictProvider> Providers);

/// <summary>
/// Finds mods that overwrite the same pak-internal path. Content is hashed
/// lazily only for colliding paths, so a scan costs one read per collision
/// rather than one per file.
/// </summary>
public static class StaticConflictAnalyzer
{
    /// <summary>
    /// Reports every path provided by two or more inventories.
    /// </summary>
    /// <param name="inventories">Asset listings, one per scanned pak.</param>
    /// <param name="readContent">
    /// Reads (pak path, internal path) to bytes; throwing or returning
    /// empty marks that provider as unreadable (see <see cref="StaticConflictKind.Unknown"/>).
    /// </param>
    public static IReadOnlyList<StaticConflict> Analyze(
        IReadOnlyList<PakInventory> inventories,
        Func<string, string, byte[]> readContent)
    {
        var byPath = new Dictionary<string, List<PakInventory>>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var inventory in inventories)
        {
            foreach (var path in inventory.InternalPaths)
            {
                if (!byPath.TryGetValue(path, out var owners))
                {
                    owners = new List<PakInventory>();
                    byPath[path] = owners;
                }
                owners.Add(inventory);
            }
        }

        var conflicts = new List<StaticConflict>();
        foreach (var path in byPath.Keys.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var owners = byPath[path];
            if (owners.Count < 2)
            {
                continue;
            }

            var providers = new List<ConflictProvider>();
            var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var readFailures = 0;
            foreach (var owner in owners)
            {
                byte[]? content = null;
                try
                {
                    content = readContent(owner.PakPath, path);
                }
                catch
                {
                    content = null;
                }
                var sha = content is null or { Length: 0 } ? null : Sha256(content);
                if (sha is null)
                {
                    readFailures++;
                }
                providers.Add(new ConflictProvider(owner.FileName, sha));
                if (sha is not null)
                {
                    hashes.Add(sha);
                }
            }

            // Content that could not be read cannot prove equality or
            // difference; report Unknown instead of guessing Duplicate.
            var kind = readFailures > 0
                ? StaticConflictKind.Unknown
                : hashes.Count <= 1
                    ? StaticConflictKind.Duplicate
                    : StaticConflictKind.Overwrite;
            conflicts.Add(new StaticConflict(path, kind, providers));
        }
        return conflicts;
    }

    public static string Sha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
