using System.Diagnostics;
using RoNCT.Core.Detection;
using Xunit;

namespace RoNCT.Tests.Detection;

public sealed class ProcessTreeTests
{
    [Fact]
    public void LiveDescendantsAndSelf_IncludesSpawnedChild()
    {
        var child = Process.Start(new ProcessStartInfo(
            "cmd.exe", "/c ping 127.0.0.1 -n 5 > nul")
        {
            UseShellExecute = false,
        });
        Assert.NotNull(child);
        try
        {
            var tree = ProcessTree.LiveDescendantsAndSelf(Environment.ProcessId);
            Assert.Contains(child.Id, tree);
            Assert.Contains(Environment.ProcessId, tree);
        }
        finally
        {
            try { child.Kill(entireProcessTree: true); } catch { /* gone */ }
            child.Dispose();
        }
    }

    [Fact]
    public void LiveDescendantsAndSelf_DeadRoot_ExcludesIt()
    {
        var tree = ProcessTree.LiveDescendantsAndSelf(int.MaxValue);
        Assert.DoesNotContain(int.MaxValue, tree);
    }
}
