using System;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.Text;
using Veldrid;
using Xunit;
using DesignSizeU = NitroSharp.SizeU<NitroSharp.DesignPixel>;

namespace NitroSharp.Tests;

public sealed class MilestoneATests
{
    [Fact]
    public void ResolveSpriteTexturePrefersImageEntityOverVfs()
    {
        (World world, Process _, Thread _) = CreateWorld();
        var image = new Image(
            EntityName.Parse("title_image"),
            world.CurrentProcess.CurrentThread,
            SpriteTexture.SolidColor(new RgbaFloat(1, 0, 0, 1), new DesignSizeU(16, 24)));
        world.AddEntity(image);
        image.SetAlias(EntityAlias.Parse("title_alias"));
        world.BeginFrame();

        SpriteTexture byName = Builtins.ResolveSpriteTexture(
            world,
            "title_image",
            null,
            _ => throw new InvalidOperationException("VFS should not be queried for an Image entity."));
        Assert.Equal(SpriteTextureKind.SolidColor, byName.Kind);
        Assert.Equal(16u, byName.SourceRectangle!.Value.Width);
        Assert.Equal(24u, byName.SourceRectangle!.Value.Height);

        SpriteTexture byAlias = Builtins.ResolveSpriteTexture(
            world,
            "title_alias",
            null,
            _ => throw new InvalidOperationException("VFS should not be queried for an Image alias."));
        Assert.Equal(SpriteTextureKind.SolidColor, byAlias.Kind);
        Assert.Equal(24u, byAlias.SourceRectangle!.Value.Height);
    }

    [Fact]
    public void LockBlocksWildcardDeleteAndUnlockRestoresIt()
    {
        (World world, Process _, Thread thread) = CreateWorld();
        var kept = new TestEntity("kept", thread);
        var removed = new TestEntity("removed", thread);
        world.AddEntity(kept);
        world.AddEntity(removed);
        world.BeginFrame();

        Assert.True(kept.Request(NsEntityAction.Lock));
        Assert.True(kept.IsLocked);
        world.DestroyEntities(EntityQuery.Parse("*"));
        Assert.NotNull(thread.TryGetChild(EntityName.Parse("kept")));
        Assert.Null(thread.TryGetChild(EntityName.Parse("removed")));

        Assert.True(kept.Request(NsEntityAction.Unlock));
        Assert.False(kept.IsLocked);
        world.DestroyEntities(EntityQuery.Parse("*"));
        Assert.Null(thread.TryGetChild(EntityName.Parse("kept")));
    }

    [Fact]
    public void ALockedLayerSurvivesAWildcardDeleteButItsContentsDoNot()
    {
        (World world, Process _, Thread thread) = CreateWorld();
        var layer = world.AddEntity(new TestEntity("layer", thread));
        layer.SetAlias(EntityAlias.Parse("layer"));
        layer.Request(NsEntityAction.Lock);
        var stand = world.AddEntity(new TestEntity("StL02", layer));
        stand.SetAlias(EntityAlias.Parse("StL02"));
        var text = world.AddEntity(new TestEntity("text", layer));
        text.SetAlias(EntityAlias.Parse("text"));
        text.Request(NsEntityAction.Lock);
        world.BeginFrame();

        // What scripts call to leave nothing on screen: standing pictures go, their layer stays.
        world.DestroyEntities(EntityQuery.Parse("@*"));
        world.DestroyEntities(EntityQuery.Parse("*"));

        Assert.Same(layer, thread.TryGetChild(EntityName.Parse("layer")));
        Assert.Null(layer.TryGetChild(EntityName.Parse("StL02")));
        Assert.Same(text, layer.TryGetChild(EntityName.Parse("text")));
    }

    [Fact]
    public void EraseAndEnterControlEntityAndDescendantVisibility()
    {
        (World world, Process _, Thread thread) = CreateWorld();
        var parent = new TestEntity("parent", thread);
        var child = new TestEntity("child", parent);
        world.AddEntity(parent);
        world.AddEntity(child);
        world.BeginFrame();
        Assert.True(parent.IsEffectivelyEnabled);
        Assert.True(child.IsEffectivelyEnabled);

        Assert.True(parent.Request(NsEntityAction.Disable));
        Assert.False(parent.IsEnabled);
        Assert.False(parent.IsEffectivelyEnabled);
        Assert.False(child.IsEffectivelyEnabled);

        Assert.True(parent.Request(NsEntityAction.Enable));
        Assert.True(parent.IsEnabled);
        Assert.True(parent.IsEffectivelyEnabled);
        Assert.True(child.IsEffectivelyEnabled);

        Assert.True(child.Request(NsEntityAction.Disable));
        Assert.False(child.IsEffectivelyEnabled);
        Assert.True(child.Request(NsEntityAction.Enable));
        Assert.True(child.IsEffectivelyEnabled);
    }

    [Fact]
    public void ChoiceClickActivatesMatchingChoiceAndUpdatesVisualState()
    {
        (World world, Process _, Thread thread) = CreateWorld();
        Choice choiceA = AddChoice(world, thread, "A", 10, 20, 100, 40);
        Choice choiceB = AddChoice(world, thread, "B", 200, 20, 100, 40);
        world.BeginFrame();

        var controller = new ChoiceController(world);
        var click = new ChoiceInputState(
            PointerPosition: new Vector2(20, 30),
            HasPointer: true,
            PointerPressed: true,
            PointerDown: true,
            Confirm: false,
            Left: false,
            Right: false,
            Up: false,
            Down: false);

        EntityQuery queryA = EntityQuery.Parse("A");
        EntityQuery queryB = EntityQuery.Parse("B");
        Assert.True(controller.HandleInputEvents(queryA, click, frameId: 1));
        Assert.False(controller.HandleInputEvents(queryB, click, frameId: 1));
        Assert.True(choiceA.IsPressed);
        Assert.False(choiceA.MouseUsual!.IsEnabled);
        Assert.True(choiceA.MouseClick!.IsEnabled);
        Assert.False(choiceB.IsHighlighted);
    }

    [Fact]
    public void SetNextFocusNavigatesWithDirectionsAndConfirmActivates()
    {
        (World world, Process _, Thread thread) = CreateWorld();
        Choice choiceA = AddChoice(world, thread, "A", 10, 20, 100, 40);
        Choice choiceB = AddChoice(world, thread, "B", 200, 20, 100, 40);
        world.BeginFrame();

        var controller = new ChoiceController(world);
        controller.SetNextFocus(
            EntityQuery.Parse("A/MouseUsual/hit"),
            EntityQuery.Parse("B/MouseUsual/hit"),
            NsFocusDirection.Down);

        var down = new ChoiceInputState(
            Vector2.Zero, false, false, false, false, false, false, false, true);
        var queryA = EntityQuery.Parse("A");
        var queryB = EntityQuery.Parse("B");
        Assert.False(controller.HandleInputEvents(queryA, down, frameId: 1));
        Assert.False(controller.HandleInputEvents(queryB, down, frameId: 1));
        Assert.True(choiceB.IsHighlighted);
        Assert.False(choiceA.IsHighlighted);
        Assert.True(choiceB.MouseOver!.IsEnabled);
        Assert.False(choiceB.MouseUsual!.IsEnabled);

        var confirm = new ChoiceInputState(
            Vector2.Zero, false, false, false, true, false, false, false, false);
        Assert.False(controller.HandleInputEvents(queryA, confirm, frameId: 2));
        Assert.True(controller.HandleInputEvents(queryB, confirm, frameId: 2));
        Assert.True(choiceB.IsPressed);
    }

    [Fact]
    public void ThreadStartStopPauseResumeAndChoiceProcessTriggers()
    {
        (World world, Process _, Thread thread) = CreateWorld();
        world.BeginFrame();

        var child = new Thread(EntityName.Parse("worker"), thread, default, isMain: false);
        world.AddEntity(child);
        world.BeginFrame();
        Assert.False(child.IsRunning);

        Assert.True(child.Request(NsEntityAction.Start));
        Assert.True(child.IsRunning);
        Assert.True(child.Request(NsEntityAction.Pause));
        Assert.True(child.IsPaused);
        Assert.True(child.Request(NsEntityAction.Resume));
        Assert.False(child.IsPaused);
        Assert.True(child.Request(NsEntityAction.Stop));
        Assert.False(child.IsRunning);

        Choice choice = AddChoice(world, thread, "A", 10, 20, 100, 40);
        var overProcess = new Thread(
            EntityName.Parse("button"), choice.MouseOver, default, isMain: false);
        var leaveProcess = new Thread(
            EntityName.Parse("button"), choice.MouseLeave, default, isMain: false);
        world.AddEntity(overProcess);
        world.AddEntity(leaveProcess);
        world.BeginFrame();

        var controller = new ChoiceController(world);
        var move = new ChoiceInputState(
            PointerPosition: new Vector2(20, 30),
            HasPointer: true,
            PointerPressed: false,
            PointerDown: false,
            Confirm: false,
            Left: false,
            Right: false,
            Up: false,
            Down: false,
            PointerMoved: true);
        Assert.False(controller.HandleInputEvents(EntityQuery.Parse("A"), move, frameId: 1));
        Assert.True(overProcess.IsRunning);

        var leave = new ChoiceInputState(
            PointerPosition: Vector2.Zero,
            HasPointer: true,
            PointerPressed: false,
            PointerDown: false,
            Confirm: false,
            Left: false,
            Right: false,
            Up: false,
            Down: false,
            PointerMoved: true);
        Assert.False(controller.HandleInputEvents(EntityQuery.Parse("A"), leave, frameId: 2));
        Assert.True(leaveProcess.IsRunning);
    }

    private static Choice AddChoice(World world, Thread thread, string name, float x, float y, uint width, uint height)
    {
        var choice = new Choice(EntityName.Parse(name), thread);
        world.AddEntity(choice);
        choice.InitializeParts(world);
        var hit = new Sprite(
            EntityName.Parse("hit"),
            choice.MouseUsual,
            priority: 10,
            SpriteTexture.SolidColor(RgbaFloat.White, new DesignSizeU(width, height)));
        hit.Transform.Position = new Vector3(x, y, 0);
        world.AddEntity(hit);
        return choice;
    }

    private static (World World, Process Process, Thread Thread) CreateWorld()
    {
        var process = new Process(EntityName.Parse("test"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        return (new World(process, thread), process, thread);
    }
}
