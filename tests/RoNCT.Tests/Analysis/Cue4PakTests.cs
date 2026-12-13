using RoNCT.Analysis;
using Xunit;

namespace RoNCT.Tests.Analysis;

public sealed class Cue4PakTests
{
    [SkippableFact]
    public void ListsAssets_OnRealSamplePak()
    {
        var sample = ReadyOrNotFixture.Sample;
        Skip.If(sample is null, ReadyOrNotFixture.SkipReason);

        var inspector = new Cue4PakInspector();
        var assets = inspector.ListAssets(sample!.Value.Pak);

        Assert.Contains(
            assets,
            path => path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact]
    public void ReadFile_ReturnsSampleUassetBytes()
    {
        var sample = ReadyOrNotFixture.Sample;
        Skip.If(sample is null, ReadyOrNotFixture.SkipReason);

        var bytes = new Cue4PakReader().ReadFile(sample!.Value.Pak, sample.Value.Uasset);

        Assert.True(bytes.Length > 100);
    }
}
