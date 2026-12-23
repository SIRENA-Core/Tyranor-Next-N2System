using System;
using System.Numerics;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using NitroSharp.Text;
using Xunit;
using DesignSize = NitroSharp.Size<NitroSharp.DesignPixel>;

namespace NitroSharp.Tests;

public sealed class CameraTests
{
    private static readonly Vector2 s_center = new(512, 288);

    // Zoom values with which scripts bring a picture of that priority back to its own size.
    [Theory]
    [InlineData(1000, 10, 990)]
    [InlineData(1000, 15, 985)]
    [InlineData(1000, 250, 750)]
    [InlineData(1000, 800, 200)]
    [InlineData(500, 500, 1000)]
    public void PriorityIsTheDepthOfAnItem(float z, int priority, float zoom)
    {
        Camera camera = Create(0, 0, z);
        Assert.True(camera.TryGetView(priority, s_center, 1, out Matrix4x4 view));
        Assert.Equal(1, view.M11 * zoom / 1000, 4);
        Assert.Equal(s_center, Vector2.Transform(s_center, view));
    }

    [Fact]
    public void TheViewFollowsTheCamera()
    {
        // mc03_015vs moves the camera and a figure by the same amount to keep it in the middle.
        Camera camera = Create(2048, 144, 1000);
        Assert.True(camera.TryGetView(250, s_center, 2, out Matrix4x4 view));
        Vector2 figure = s_center + new Vector2(2048, 144) * 2;
        Assert.Equal(s_center, Vector2.Transform(figure, view));
        Assert.True(Vector2.Transform(figure + Vector2.UnitX, view).X > s_center.X);
    }

    [Fact]
    public void WhatTheCameraHasPassedIsNotDrawn()
    {
        Camera camera = Create(0, 0, 2000);
        Assert.False(camera.TryGetView(0, s_center, 1, out _));
        camera.MoveTo(Relative(0), Relative(0), new NsNumeric(550, false), TimeSpan.Zero, default);
        Assert.True(camera.TryGetView(0, s_center, 1, out _));
    }

    [Fact]
    public void MovingKeepsWaitActionWaitingUntilItIsThere()
    {
        var process = new Process(EntityName.Parse("test"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        var world = new World(process, thread);
        Camera camera = world.AddEntity(Create(100, 0, 1000, thread));

        camera.MoveTo(Relative(-200), Relative(50), new NsNumeric(100, true), TimeSpan.FromMilliseconds(500), default);
        camera.Advance(0);
        camera.Advance(250);
        Assert.Equal(new Vector3(0, 25, 1050), camera.Position);
        Assert.True(camera.IsBusy);
        Assert.True(camera.IsAnimationActive(AnimationKind.Move));

        camera.Advance(250);
        Assert.Equal(new Vector3(-100, 50, 1100), camera.Position);
        Assert.False(camera.IsBusy);
        Assert.False(camera.IsAnimationActive(AnimationKind.Move));
    }

    private static NsCoordinate Relative(float value) => NsCoordinate.FromValue(ConstantValue.Delta(value));

    private static Camera Create(float x, float y, float z, Entity? parent = null)
    {
        var camera = new Camera(EntityName.Parse("cam"), parent);
        camera.MoveTo(NsCoordinate.FromValue(ConstantValue.Number(x)), NsCoordinate.FromValue(ConstantValue.Number(y)),
            new NsNumeric(z, false), TimeSpan.Zero, default);
        return camera;
    }
}

public sealed class ScreenEffectTests
{
    [Fact]
    public void StopLeavesAPictureWhereItIs()
    {
        var item = new SolidColorRect("rect", null, 0, default, new DesignSize(10, 10));
        item.Scale(new Vector3(3), TimeSpan.FromSeconds(1), default);
        item.AdvanceAnimations(0);
        item.AdvanceAnimations(500);
        Assert.True(item.IsBusy);

        Assert.True(item.Request(NsEntityAction.Pause));
        item.AdvanceAnimations(500);
        Assert.False(item.IsBusy);
        Assert.Equal(new Vector3(2), item.Transform.Scale);
        Assert.True(item.Request(NsEntityAction.Resume));
        Assert.True(item.IsBusy);

        Assert.True(item.Request(NsEntityAction.Stop));
        item.AdvanceAnimations(500);
        Assert.False(item.IsBusy);
        Assert.Equal(new Vector3(2), item.Transform.Scale);
    }

    [Fact]
    public void DropsTakeTheirSettingsFromTheScriptAndStayInTheirArea()
    {
        ParticleSettings settings = ParticleSettings.For("Drop", name => name switch
        {
            "drop_image" => ConstantValue.String("cg/ef/efDro_雪001.png"),
            "drop_dencity" => ConstantValue.Number(30),
            "drop_speed" => ConstantValue.Number(7),
            _ => ConstantValue.Null
        })!;
        Assert.Equal(("cg/ef/efDro_雪001.png", 30, 7f, 64f), (settings.Image, settings.Density, settings.Speed, settings.Swing));

        var effect = new ParticleEffect("snow", null, 800, new DesignSize(1024, 580), settings, null);
        float before = effect.Particles[0].Position.Y;
        effect.Advance(1000.0f / 60);
        Assert.NotEqual(before, effect.Particles[0].Position.Y);
        for (int i = 0; i < 500; i++) { effect.Advance(33); }
        foreach (ParticleEffect.Particle drop in effect.Particles)
        {
            Assert.InRange(drop.Position.X, 0, 1024);
            Assert.InRange(drop.Position.Y, 0, 580 + 32);
        }
        Assert.Null(ParticleSettings.For("Sepia", _ => ConstantValue.Null));
        Assert.True(ParticleSettings.For("Rain", _ => ConstantValue.Null) is { IsRain: true, Density: 64, Speed: 128 });
    }

    [Theory]
    [InlineData("cg/efDro_001.png", "cg/efDro_002.png")]
    [InlineData("cg/efDro_099.png", "cg/efDro_100.png")]
    [InlineData("cg/snow.png", null)]
    public void NumberedDropImagesBelongTogether(string path, string? next)
        => Assert.Equal(next, ParticleEffect.NextImage(path));

    [Fact]
    public void ADistortionReachesItsAmplitudeAndKeepsMoving()
    {
        Assert.Equal(DistortionKind.LowWave, Distortion.Parse("LowWave "));
        Assert.Equal(DistortionKind.None, Distortion.Parse("null"));
        Assert.Equal(DistortionKind.None, Distortion.Parse("3"));

        var wave = new Distortion(DistortionKind.SuperWave, 0, 0.5f, TimeSpan.FromMilliseconds(50), default);
        wave.Advance(25);
        Assert.Equal(0.25f, wave.Amplitude, 3);
        wave.Advance(1000);
        Assert.Equal(0.5f, wave.Amplitude, 3);
        float time = wave.Time;
        wave.Advance(100);
        Assert.Equal(0.5f, wave.Amplitude, 3);
        Assert.True(wave.Time > time);
    }
}
