using RoNCT.Analysis;
using Xunit;

namespace RoNCT.Tests.Analysis;

public sealed class Cue4AnalysisSessionTests
{
    [SkippableFact]
    public void ReusedSession_ListsAndReadsRealPakTwice()
    {
        var sample = ReadyOrNotFixture.Sample;
        Skip.If(sample is null, ReadyOrNotFixture.SkipReason);

        using var session = new Cue4AnalysisSession();

        var firstList = session.ListAssets(sample!.Value.Pak);
        var firstBytes = session.ReadFile(sample.Value.Pak, sample.Value.Uasset);
        var secondList = session.ListAssets(sample.Value.Pak);
        var secondBytes = session.ReadFile(sample.Value.Pak, sample.Value.Uasset);

        Assert.Equal(firstList, secondList);
        Assert.Equal(firstBytes, secondBytes);
        Assert.True(firstBytes.Length > 100);
    }
}
