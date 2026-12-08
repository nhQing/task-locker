using TaskLocker.Core.Services;
using static TaskLocker.Core.Tests.TestWindows;

namespace TaskLocker.Core.Tests;

public class ProcessTreeTests
{
    [Fact]
    public void DescendantsAndSelf_CollectsWholeSubtree()
    {
        var tree = new ProcessTree(
        [
            Process(1, "root.exe", parent: 0),
            Process(2, "chrome.exe", parent: 1),
            Process(3, "chrome.exe", parent: 2),
            Process(4, "chrome.exe", parent: 3),
            Process(5, "other.exe", parent: 1),
        ]);

        Assert.Equal([2, 3, 4], tree.DescendantsAndSelf([2]).Order());
    }

    [Fact]
    public void Ancestors_StopsOnCycle()
    {
        var tree = new ProcessTree(
        [
            Process(10, "a.exe", parent: 11),
            Process(11, "b.exe", parent: 10),
        ]);

        Assert.Equal([11], tree.Ancestors(10).Select(p => p.ProcessId));
    }

    [Fact]
    public void Ancestors_StopsWhenParentIsGone()
    {
        var tree = new ProcessTree([Process(20, "orphan.exe", parent: 12345)]);

        Assert.Empty(tree.Ancestors(20));
    }

    [Fact]
    public void SumWorkingSet_IgnoresMissingPids()
    {
        var tree = new ProcessTree([Process(1, "a.exe", memory: 100), Process(2, "b.exe", memory: 50)]);

        Assert.Equal(150, tree.SumWorkingSet([1, 2, 3]));
    }
}
