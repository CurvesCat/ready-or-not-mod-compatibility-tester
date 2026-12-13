using RoNCT.Core.Analysis;
using Xunit;

namespace RoNCT.Tests.Analysis;

public sealed class AnalysisTests
{
    [Fact]
    public void UePaths_ToGamePath_StripsContentPrefixAndExtension()
    {
        var path = "ReadyOrNot/Content/Mods/Weapons/Gun.uasset";
        Assert.Equal("/Game/Mods/Weapons/Gun", UePaths.ToGamePath(path));
    }

    [Fact]
    public void UePaths_ToGamePath_NormalizesBareContentPrefix()
    {
        Assert.Equal("/Game/Mods/X", UePaths.ToGamePath("Content/Mods/X.uasset"));
    }

    [Fact]
    public void UePaths_ToGamePath_MapsPluginContentToMount()
    {
        Assert.Equal(
            "/Foo/Bar/Baz",
            UePaths.ToGamePath("ReadyOrNot/Plugins/Foo/Content/Bar/Baz.uasset"));
        Assert.Equal(
            "/Foo/Bar/Baz",
            UePaths.ToGamePath("Plugins/Foo/Content/Bar/Baz.uasset"));
    }

    [Theory]
    [InlineData("/Game/Mods/X", true)]
    [InlineData("/Foo/Bar", true)]
    [InlineData("/Script/Engine.Actor", false)]
    [InlineData("/Engine/BasicShapes/Cube", false)]
    [InlineData("Relative/Path", false)]
    public void UePaths_IsGameReference_AcceptsMountsExcludingScriptAndEngine(
        string reference, bool expected)
    {
        Assert.Equal(expected, UePaths.IsGameReference(reference));
    }

    [Fact]
    public void ProviderMap_MatchesPluginMountReference()
    {
        var inventories = new[]
        {
            new PakInventory("a.pak", "a.pak", new[] { "ReadyOrNot/Plugins/Foo/Content/Bar/Baz.uasset" }),
            new PakInventory("b.pak", "b.pak", new[] { "ReadyOrNot/Content/Mods/Uses.uasset" }),
        };
        var map = ProviderMap.Build(inventories);

        var (mod, confidence) = ProviderMap.MatchReference("/Foo/Bar/Baz", map, "b.pak");

        Assert.Equal("a.pak", mod);
        Assert.Equal("high", confidence);
    }

    [Fact]
    public void ProviderMap_IgnoresScriptReferences()
    {
        var inventories = new[]
        {
            new PakInventory("a.pak", "a.pak", new[] { "Content/Mods/Weapons/Gun.uasset" }),
        };
        var map = ProviderMap.Build(inventories);

        var (mod, _) = ProviderMap.MatchReference("/Script/Engine.Actor", map, "a.pak");

        Assert.Null(mod);
    }

    [Fact]
    public void AssetLimitPolicy_PositiveValueIsCap_NonPositiveIsUnlimited()
    {
        Assert.Equal(50, AssetLimitPolicy.Resolve(50));
        Assert.Equal(int.MaxValue, AssetLimitPolicy.Resolve(0));
        Assert.Equal(int.MaxValue, AssetLimitPolicy.Resolve(-1));
    }

    [Fact]
    public void ProviderMap_MatchesReferenceAcrossMods_WithHighConfidence()
    {
        var inventories = new[]
        {
            new PakInventory("a.pak", "a.pak", new[] { "Content/Mods/Weapons/Gun.uasset" }),
            new PakInventory("b.pak", "b.pak", new[] { "Content/Mods/Weapons/Gun.uasset" }),
        };
        var map = ProviderMap.Build(inventories);

        var (mod, confidence) = ProviderMap.MatchReference("/Game/Mods/Weapons/Gun", map, "b.pak");

        Assert.Equal("a.pak", mod);
        Assert.Equal("high", confidence);
    }

    [Fact]
    public void StaticConflict_MarksOverwrite_WhenContentDiffers()
    {
        var inventories = new[]
        {
            new PakInventory("a.pak", "a.pak", new[] { "Content/Shared.uasset" }),
            new PakInventory("b.pak", "b.pak", new[] { "Content/Shared.uasset" }),
        };
        var conflicts = StaticConflictAnalyzer.Analyze(
            inventories,
            (pak, _) => System.Text.Encoding.UTF8.GetBytes(pak.StartsWith("a") ? "version-a" : "version-b"));

        var conflict = Assert.Single(conflicts);
        Assert.Equal(StaticConflictKind.Overwrite, conflict.Kind);
        Assert.Equal(2, conflict.Providers.Count);
    }

    [Fact]
    public void StaticConflict_MarksDuplicate_WhenContentIdentical()
    {
        var inventories = new[]
        {
            new PakInventory("a.pak", "a.pak", new[] { "Content/Shared.uasset" }),
            new PakInventory("b.pak", "b.pak", new[] { "Content/Shared.uasset" }),
        };
        var content = System.Text.Encoding.UTF8.GetBytes("same");
        var conflicts = StaticConflictAnalyzer.Analyze(inventories, (_, _) => content);

        Assert.Equal(StaticConflictKind.Duplicate, Assert.Single(conflicts).Kind);
    }

    [Fact]
    public void StaticConflict_MarksUnknown_WhenContentUnreadable()
    {
        var inventories = new[]
        {
            new PakInventory("a.pak", "a.pak", new[] { "Content/Shared.uasset" }),
            new PakInventory("b.pak", "b.pak", new[] { "Content/Shared.uasset" }),
        };
        var conflicts = StaticConflictAnalyzer.Analyze(
            inventories,
            (pak, _) => pak.StartsWith("a")
                ? System.Text.Encoding.UTF8.GetBytes("content")
                : throw new IOException("unreadable pak"));

        var conflict = Assert.Single(conflicts);
        Assert.Equal(StaticConflictKind.Unknown, conflict.Kind);
    }
}
