using RoNCT.Analysis;

namespace RoNCT.Tests;

/// <summary>
/// Locates a real Ready or Not mod pak for the CUE4Parse integration tests.
/// These tests exercise engine-pak parsing, which needs actual cooked assets;
/// when no game installation is present (CI runners) the tests skip loudly
/// instead of silently pretending to pass.
/// </summary>
internal static class ReadyOrNotFixture
{
    private static readonly string[] PaksRoots =
    {
        @"C:\Program Files (x86)\Steam\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"D:\SteamLibrary\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"E:\SteamLibrary\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
        @"F:\SteamLibrary\steamapps\common\Ready Or Not\ReadyOrNot\Content\Paks",
    };

    private static readonly Lazy<(string Pak, string Uasset)?> Cached = new(Probe);

    public static (string Pak, string Uasset)? Sample => Cached.Value;

    public const string SkipReason =
        "requires a local Ready or Not installation with at least one mountable mod pak";

    /// <summary>Mod-named paks under the first existing install root, smallest first.</summary>
    public static IEnumerable<string> EnumerateModPaks()
    {
        var root = PaksRoots.FirstOrDefault(Directory.Exists);
        if (root is null)
        {
            return Array.Empty<string>();
        }
        return Directory.EnumerateFiles(root, "*.pak")
            .Where(path => RoNCT.Core.Selection.PakSource.IsModPak(Path.GetFileName(path)))
            .OrderBy(path => new FileInfo(path).Length);
    }

    private static (string Pak, string Uasset)? Probe()
    {
        foreach (var root in PaksRoots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }
            foreach (var pak in Directory.EnumerateFiles(root, "*.pak")
                         .OrderBy(path => new FileInfo(path).Length))
            {
                var match = TryProbe(pak);
                if (match is not null)
                {
                    return match;
                }
            }
        }
        return null;
    }

    private static (string, string)? TryProbe(string pak)
    {
        try
        {
            using var session = new Cue4AnalysisSession();
            var uasset = session.ListAssets(pak)
                .FirstOrDefault(path => path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase));
            if (uasset is null)
            {
                return null;
            }
            return session.ReadFile(pak, uasset).Length > 100 ? (pak, uasset) : null;
        }
        catch
        {
            return null;
        }
    }
}
