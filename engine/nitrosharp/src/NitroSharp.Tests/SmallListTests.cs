using System.Linq;
using NitroSharp.Common;
using NitroSharp.NsScript;
using Xunit;

namespace NitroSharp.Tests;

public sealed class SmallListTests
{
    [Fact]
    public void ARefilledListHoldsOnlyTheNewElements()
    {
        var list = new SmallList<int>();
        for (int i = 0; i < 6; i++) { list.Add(i); }
        list.Clear();
        for (int i = 100; i < 109; i++) { list.Add(i); }

        Assert.Equal(Enumerable.Range(100, 9), list.AsSpan().ToArray());
    }

    [Fact]
    public void RemovingKeepsTheOtherElementsAcrossTheInlineBoundary()
    {
        var list = new SmallList<int>();
        for (int i = 0; i < 6; i++) { list.Add(i); }
        foreach (int removed in new[] { 1, 0, 5 })
        {
            list.Remove(removed);
        }
        Assert.Equal([2, 3, 4], list.AsSpan().ToArray().Order());

        list.Clear();
        list.Add(7);
        list.Add(8);
        list.Remove(7);
        Assert.Equal([8], list.AsSpan().ToArray());
    }

    // A menu erases "me*/MouseUsual/hit" among many "me*" siblings, then waits for its backdrop.
    [Fact]
    public void AWildcardPathMatchesOnlyItsFullLength()
    {
        var process = new Process(EntityName.Parse("menu"), null, new NitroSharp.Text.FontSettings());
        var main = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        var world = new World(process, main);
        world.AddEntity(new TestEntity("me-backdrop", main));
        for (int i = 0; i < 16; i++)
        {
            var button = world.AddEntity(new TestEntity("me" + i, main));
            var usual = world.AddEntity(new TestEntity("MouseUsual", button));
            world.AddEntity(new TestEntity("hit", usual));
        }
        world.BeginFrame();

        string[] matches = world.Query(EntityQuery.Parse("me*/MouseUsual/hit")).AsSpan().ToArray()
            .Select(x => x.GetAbsolutePath()).ToArray();

        Assert.Equal(16, matches.Length);
        Assert.All(matches, path => Assert.EndsWith("/MouseUsual/hit", path));
    }
}
