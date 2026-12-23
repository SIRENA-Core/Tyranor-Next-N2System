using System;
using System.IO;
using System.Numerics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using NitroSharp.Saving;

namespace NitroSharp.Graphics;

/// <summary>
/// CreateCamera: a viewpoint for everything created under it. X and Y are the offset from the
/// middle of the screen. The priority of an item is also its depth, and a larger Z is nearer, so
/// an item is <c>2000 - Z - priority</c> away and drawn at 1000 / distance of its size: scripts
/// put a picture of priority 250 before a camera at Z 1000 and give it a Zoom of 750 to get it
/// back to its normal size.
/// </summary>
internal sealed class Camera(EntityName name, Entity? parent) : Entity(name, parent), ISaveableEntity
{
    public const string EntityKind = "camera";

    private const float UnitDistance = 1000;
    private const float NearPlane = 1;

    private Vector3 _position;
    private CameraAnimation? _animation;

    public ref Vector3 Position => ref _position;

    public override bool IsBusy => _animation is not null;

    public override bool IsAnimationActive(AnimationKind animationKind)
        => animationKind == AnimationKind.Move && _animation is not null;

    public void MoveTo(NsCoordinate x, NsCoordinate y, NsNumeric z, TimeSpan duration, NsEaseFunction easeFunction)
    {
        Vector3 target = _position;
        target.X = Axis(x, target.X);
        target.Y = Axis(y, target.Y);
        z.AssignTo(ref target.Z);
        if (duration > TimeSpan.Zero)
        {
            _animation = new CameraAnimation(this, _position, target, duration, easeFunction);
        }
        else
        {
            _animation = null;
            _position = target;
        }

        // Center and Middle look straight ahead.
        static float Axis(NsCoordinate coordinate, float current) => coordinate switch
        {
            { Kind: NsCoordinateKind.Value, Value: var value } => value.isRelative ? current + value.pos : value.pos,
            _ => 0
        };
    }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        Advance(ctx.DeltaTime);
    }

    internal void Advance(float milliseconds)
    {
        if (_animation?.Update(milliseconds) is false) { _animation = null; }
    }

    /// <summary>What to apply to the screen transform of an item; false when it is behind the camera.</summary>
    public bool TryGetView(int priority, Vector2 screenCenter, float renderScale, out Matrix4x4 view)
    {
        float distance = 2 * UnitDistance - _position.Z - priority;
        if (distance < NearPlane)
        {
            view = Matrix4x4.Identity;
            return false;
        }
        float scale = UnitDistance / distance;
        Vector2 target = screenCenter + new Vector2(_position.X, _position.Y) * renderScale;
        view = Matrix4x4.CreateTranslation(new Vector3(-target, 0))
            * Matrix4x4.CreateScale(scale, scale, 1)
            * Matrix4x4.CreateTranslation(new Vector3(screenCenter, 0));
        return true;
    }

    string ISaveableEntity.SaveKind => EntityKind;

    void ISaveableEntity.Save(BinaryWriter writer)
    {
        writer.Write(_position);
        writer.Write(_animation is not null);
        if (_animation is null) { return; }
        (Vector3 start, Vector3 end) = _animation.Range;
        writer.Write(start);
        writer.Write(end);
        writer.Write(_animation.Duration.Ticks);
        _animation.SaveProgress(writer);
    }

    public static Entity Load(EntityName name, Entity parent, BinaryReader reader)
    {
        var camera = new Camera(name, parent) { _position = reader.ReadVector3() };
        if (reader.ReadBoolean())
        {
            Vector3 start = reader.ReadVector3(), end = reader.ReadVector3();
            var duration = TimeSpan.FromTicks(reader.ReadInt64());
            camera._animation = new CameraAnimation(camera, start, end, duration, (NsEaseFunction)reader.ReadInt32());
            camera._animation.LoadProgress(reader.ReadSingle(), reader.ReadBoolean());
        }
        return camera;
    }
}

internal sealed class CameraAnimation(
    Camera camera, Vector3 start, Vector3 end, TimeSpan duration, NsEaseFunction easeFunction)
    : Vector3Animation<Camera>(camera, start, end, duration, easeFunction)
{
    protected override ref Vector3 GetValueRef() => ref _entity.Position;
}
