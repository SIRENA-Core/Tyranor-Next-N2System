using NitroSharp.NsScript;
using NitroSharp.Text;
using Xunit;

namespace NitroSharp.Tests;

public sealed class AliasMapTests
{
    [Fact]
    public void WildcardsSkipReplacedAndDestroyedEntities()
    {
        var process = new Process(EntityName.Parse("test"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        var world = new World(process, thread);
        BlankEntity layer = world.AddEntity(new BlankEntity(EntityName.Parse("layer"), thread));
        BlankEntity old = Stand(layer);
        Assert.Same(old, world.Get(EntityPath.Parse("@StL01")));
        Assert.Equal(1, world.Query(EntityQuery.Parse("@St*")).Count);

        // The script waits for "@St*" after drawing the next picture under the same name.
        BlankEntity current = world.AddEntity(new BlankEntity(EntityName.Parse("StL01"), layer));
        Assert.Equal(0, world.Query(EntityQuery.Parse("@St*")).Count);
        current.SetAlias(EntityAlias.Parse("StL01"));
        Assert.Same(current, world.Get(EntityPath.Parse("@StL01")));

        // Destroying the parent takes the whole subtree out of the scene.
        world.DestroyEntity(layer);
        Assert.Equal(0, world.Query(EntityQuery.Parse("@St*")).Count);
        Assert.Null(world.Get(EntityPath.Parse("@StL01")));

        BlankEntity Stand(Entity parent)
        {
            BlankEntity entity = world.AddEntity(new BlankEntity(EntityName.Parse("StL01"), parent));
            entity.SetAlias(EntityAlias.Parse("StL01"));
            return entity;
        }
    }
}
