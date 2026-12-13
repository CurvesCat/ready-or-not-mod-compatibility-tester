using RoNCT.Core.Plan;
using Xunit;

namespace RoNCT.Tests.Plan;

public sealed class DeploymentPlannerTests
{
    [Fact]
    public void Build_UnionsDependencyAndIsolatesConflictMod()
    {
        var plan = DeploymentPlanner.Build(
            new[] { "A.pak", "B.pak", "C.pak" },
            new List<IReadOnlyList<string>> { new[] { "A.pak", "B.pak" } },
            new[] { new DependencyEdge("A.pak", "C.pak") });

        // A depends on C -> grouped together; B conflicts with A.
        var groupWithC = plan.Groups.Single(g => g.Mods.Contains("A.pak"));
        Assert.Contains("C.pak", groupWithC.Mods);
        Assert.Equal("dependency", groupWithC.Reason);
        Assert.Contains("A.pak requires C.pak", groupWithC.Evidence);
        Assert.DoesNotContain("B.pak", groupWithC.Mods);

        var isolatedB = plan.Groups.Single(g => g.Mods.Count == 1 && g.Mods[0] == "B.pak");
        Assert.Equal("conflict", isolatedB.Reason);
        Assert.Contains(
            isolatedB.Evidence,
            line => line.Contains("A.pak") && line.Contains("conflicts with"));
    }

    [Fact]
    public void Build_SplitsConflictPairThatSharesADependency()
    {
        // A and B both require C: without conflict handling they would be
        // merged into one component and tested together despite overwriting
        // the same asset with different content.
        var plan = DeploymentPlanner.Build(
            new[] { "A.pak", "B.pak", "C.pak" },
            new List<IReadOnlyList<string>> { new[] { "A.pak", "B.pak" } },
            new[]
            {
                new DependencyEdge("A.pak", "C.pak"),
                new DependencyEdge("B.pak", "C.pak"),
            });

        var groupA = plan.Groups.Single(g => g.Mods.Contains("A.pak"));
        var groupB = plan.Groups.Single(g => g.Mods.Contains("B.pak"));
        Assert.NotSame(groupA, groupB);

        // C is a shared dependency and must be present in both groups so each
        // test is self-contained.
        Assert.Contains("C.pak", groupA.Mods);
        Assert.Contains("C.pak", groupB.Mods);

        Assert.NotEmpty(plan.Warnings);
    }

    [Fact]
    public void Build_NoConflicts_KeepsDependencyComponentTogether()
    {
        var plan = DeploymentPlanner.Build(
            new[] { "A.pak", "B.pak" },
            Array.Empty<IReadOnlyList<string>>(),
            new[] { new DependencyEdge("A.pak", "B.pak") });

        var group = Assert.Single(plan.Groups);
        Assert.Equal(2, group.Mods.Count);
        Assert.Equal("dependency", group.Reason);
    }

    [Fact]
    public void Build_HonorsUserGroups()
    {
        var rules = new PlannerRules();
        rules.Groups.Add(new List<string> { "X.pak", "Y.pak" });

        var plan = DeploymentPlanner.Build(
            new[] { "X.pak", "Y.pak" },
            Array.Empty<IReadOnlyList<string>>(),
            Array.Empty<DependencyEdge>(),
            rules);

        var group = plan.Groups.Single(g => g.Mods.Contains("X.pak"));
        Assert.Contains("Y.pak", group.Mods);
        Assert.Equal("user_group", group.Reason);
    }
}
