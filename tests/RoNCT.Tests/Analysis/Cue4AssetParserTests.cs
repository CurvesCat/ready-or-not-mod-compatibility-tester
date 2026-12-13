using RoNCT.Analysis;
using Xunit;

namespace RoNCT.Tests.Analysis;

public sealed class Cue4AssetParserTests
{
    [SkippableFact]
    public void ParsesImportTable_OnRealSampleAssets()
    {
        Skip.If(ReadyOrNotFixture.Sample is null, ReadyOrNotFixture.SkipReason);

        var parser = new Cue4AssetParser();
        var mountReferences = new List<string>();

        // Regression for the import-name defect: bare object names never
        // start with a mount prefix, so the dependency graph was always
        // empty. A single material legitimately imports nothing outside
        // the script classes, so scan a bounded set of paks and assets:
        // real cooked content must surface mount-qualified references
        // ("/Game/..." or a plugin mount) for cross-mod matching to work.
        foreach (var pak in ReadyOrNotFixture.EnumerateModPaks().Take(8))
        {
            try
            {
                using var session = new Cue4AnalysisSession();
                var assets = session.ListAssets(pak)
                    .Where(path => path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .Take(25)
                    .ToList();
                foreach (var asset in assets)
                {
                    byte[] uasset;
                    try
                    {
                        uasset = session.ReadFile(pak, asset);
                    }
                    catch
                    {
                        continue;
                    }
                    if (uasset.Length == 0)
                    {
                        continue;
                    }
                    var imports = parser.Parse(uasset, uexp: null);
                    mountReferences.AddRange(imports.ImportNames
                        .Where(name => name.StartsWith("/", StringComparison.Ordinal)));
                    if (mountReferences.Count > 0)
                    {
                        break;
                    }
                }
            }
            catch
            {
                // unreadable pak: try the next one
            }
            if (mountReferences.Count > 0)
            {
                break;
            }
        }

        Assert.NotEmpty(mountReferences);
    }
}
