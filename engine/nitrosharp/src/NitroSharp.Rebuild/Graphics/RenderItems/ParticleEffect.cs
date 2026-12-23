using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.NsScript;
using NitroSharp.Saving;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>
/// The "$SYSTEM_effect_drop_*" and "$SYSTEM_effect_rain_*" variables when the effect was created.
/// Speeds are pixels per 1/60 s, the swing is in pixels, rotations are degrees per 1/60 s.
/// </summary>
internal sealed record ParticleSettings(
    bool IsRain, string Image, int Density, float Speed, float Swing, Vector3 Rotation)
{
    private const int MaxDensity = 1000;

    public static ParticleSettings? For(string effect, Func<string, ConstantValue> variable)
    {
        if (effect.Equals("Rain", StringComparison.OrdinalIgnoreCase))
        {
            return new ParticleSettings(true, "", Count("rain_dencity", 64), Number("rain_speed", 128), 0, default);
        }
        if (effect.Equals("Drop", StringComparison.OrdinalIgnoreCase))
        {
            return new ParticleSettings(false, variable("drop_image").AsString() ?? "",
                Count("drop_dencity", 15), Number("drop_speed", 4), Number("drop_swing", 64),
                new Vector3(Number("drop_rotate_x", 0), Number("drop_rotate_y", 0), Number("drop_rotate_z", 0)));
        }
        return null;

        float Number(string name, float fallback) => variable(name).AsNumber() ?? fallback;
        // "dencity" is how the engine's variables are spelled.
        int Count(string name, float fallback) => (int)Math.Clamp(Number(name, fallback), 0, MaxDensity);
    }
}

/// <summary>CreateEffect "Drop" (snow, petals, sparks) and "Rain": pictures falling through an area.</summary>
internal sealed class ParticleEffect : RenderItem, ISaveableEntity
{
    public const string EntityKind = "particles";

    internal struct Particle
    {
        public Vector2 Position;
        /// <summary>0 far to 1 near: size, speed and brightness.</summary>
        public float Depth;
        public float Phase;
    }

    private const float FrameTime = 1000.0f / 60;
    private const float SwingFrames = 240;
    private const float RainWidth = 1;
    private const float RainAlpha = 0.45f;

    private readonly DesignSize _size;
    private readonly ParticleSettings _settings;
    private readonly List<AssetRef<Texture>> _images = [];
    private readonly Particle[] _particles;
    private readonly Random _random;
    private float _frames;

    public ParticleEffect(
        EntityName name, Entity? parent, int priority, DesignSize size, ParticleSettings settings, ContentManager? content)
        : base(name, parent, priority)
    {
        _size = size;
        _settings = settings;
        _random = new Random(priority);
        _particles = new Particle[settings.Density];
        foreach (ref Particle particle in _particles.AsSpan())
        {
            particle.Depth = _random.NextSingle();
            particle.Phase = _random.NextSingle();
            particle.Position = new Vector2(_random.NextSingle() * size.Width, _random.NextSingle() * size.Height);
        }
        if (content is not null && settings.Image.Length > 0) { LoadImages(content, settings.Image); }
    }

    internal ReadOnlySpan<Particle> Particles => _particles;

    /// <summary>"name001.png" stands for the numbered pictures from there on, shared out among the drops.</summary>
    internal static string? NextImage(string path)
    {
        int end = path.LastIndexOf('.');
        int start = end;
        while (start > 0 && char.IsAsciiDigit(path[start - 1])) { start--; }
        return end > start && int.TryParse(path.AsSpan(start, end - start), out int number)
            ? path[..start] + (number + 1).ToString().PadLeft(end - start, '0') + path[end..]
            : null;
    }

    private void LoadImages(ContentManager content, string path)
    {
        if (content.RequestTexture(path) is not { } first) { return; }
        _images.Add(first);
        for (string? next = NextImage(path); next is not null && _images.Count < 100; next = NextImage(next))
        {
            using (Stream? stream = content.TryOpenStream(next)) { if (stream is null) { return; } }
            if (content.RequestTexture(next) is not { } image) { return; }
            _images.Add(image);
        }
    }

    public override DesignSize GetSize(RenderContext ctx) => _size;

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        Advance(ctx.DeltaTime);
    }

    internal void Advance(float milliseconds)
    {
        float frames = milliseconds / FrameTime;
        _frames += frames;
        foreach (ref Particle particle in _particles.AsSpan())
        {
            // Near drops fall twice as fast as far ones; rain comes down as one sheet.
            float speed = _settings.Speed * (_settings.IsRain ? 1 : 0.5f + 0.5f * particle.Depth);
            particle.Position.Y += speed * frames;
            float extent = _size.Height + Margin;
            if (extent <= 0 || (particle.Position.Y >= 0 && particle.Position.Y < extent)) { continue; }
            // Starts again at the other end, somewhere else.
            particle.Position.Y = (particle.Position.Y % extent + extent) % extent;
            particle.Position.X = _random.NextSingle() * _size.Width;
        }
    }

    // How far a drop leaves the area before it starts again.
    private float Margin => _settings.IsRain ? RainLength : 32;

    private float RainLength => Math.Abs(_settings.Speed) / 2;

    public override void Render(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        if (!_settings.IsRain && _images.Count == 0) { return; }
        if (!TryGetScreenMatrix(rc, _size, Pivot, out Matrix4x4 area)) { return; }
        for (int i = 0; i < _particles.Length; i++)
        {
            ref readonly Particle particle = ref _particles[i];
            Vector4 color = Color.ToVector4();
            Texture texture;
            DesignSize size;
            float scale = 1;
            var position = new Vector2(particle.Position.X, particle.Position.Y - Margin);
            if (_settings.IsRain)
            {
                texture = rc.WhiteTexture;
                size = new DesignSize(RainWidth, RainLength);
                color.W *= RainAlpha * (0.4f + 0.6f * particle.Depth);
            }
            else
            {
                AssetRef<Texture> image = _images[i % _images.Count];
                texture = rc.Content.Get(image);
                size = rc.Content.GetTextureSize(image).Reinterpret<DesignPixel>().ToFloatSize();
                scale = 0.5f + particle.Depth;
                color.W *= 0.5f + 0.5f * particle.Depth;
                position.X += MathF.Sin((_frames / SwingFrames + particle.Phase) * MathF.Tau) * _settings.Swing / 2;
            }

            Vector3 angle = _settings.Rotation * (_frames * MathF.PI / 180);
            var center = new Vector3(size.Width / 2, size.Height / 2, 0);
            Matrix4x4 local = Matrix4x4.CreateScale(scale, center)
                * Matrix4x4.CreateRotationZ(angle.Z, center)
                * Matrix4x4.CreateRotationY(angle.Y, center)
                * Matrix4x4.CreateRotationX(angle.X, center)
                * Matrix4x4.CreateTranslation(new Vector3(position, 0));
            // A transition applies to the area as a whole, not to every drop.
            var ruleArea = new Vector4(position.X / _size.Width, position.Y / _size.Height,
                size.Width / _size.Width, size.Height / _size.Height);
            DrawQuad(ctx, texture, size, local * area, Vector2.Zero, Vector2.One, color, opaqueSource: false, ruleArea);
        }
    }

    public override void Dispose()
    {
        SetTransition(null);
        foreach (AssetRef<Texture> image in _images) { image.Dispose(); }
        _images.Clear();
    }

    string ISaveableEntity.SaveKind => EntityKind;

    void ISaveableEntity.Save(BinaryWriter writer)
    {
        writer.Write(Priority);
        writer.Write(_size.Width);
        writer.Write(_size.Height);
        writer.Write(_settings.IsRain);
        writer.Write(_settings.Image);
        writer.Write(_settings.Density);
        writer.Write(_settings.Speed);
        writer.Write(_settings.Swing);
        writer.Write(_settings.Rotation);
    }

    /// <summary>The drops are strewn anew; nobody remembers where each one was.</summary>
    public static Entity Load(EntityName name, Entity parent, BinaryReader reader, ContentManager? content)
    {
        int priority = reader.ReadInt32();
        var size = new DesignSize(reader.ReadSingle(), reader.ReadSingle());
        var settings = new ParticleSettings(reader.ReadBoolean(), reader.ReadString(),
            Math.Clamp(reader.ReadInt32(), 0, 1000), reader.ReadSingle(), reader.ReadSingle(), reader.ReadVector3());
        return new ParticleEffect(name, parent, priority, size, settings, content);
    }
}
