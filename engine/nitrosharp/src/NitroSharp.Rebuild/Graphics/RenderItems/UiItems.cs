using System;
using System.IO;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.Saving;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>
/// CreateMask: children are only visible through the red channel of the mask image.
/// CreateStencil: children are only visible where the alpha of the image reaches a threshold.
/// </summary>
internal sealed class AlphaMask : RenderItem, ISaveableEntity
{
    public const string EntityKind = "mask";

    private readonly AssetRef<Texture> _texture;

    public AlphaMask(EntityName name, Entity? parent, int priority, string source, AssetRef<Texture> texture, int threshold = 0)
        : base(name, parent, priority)
    {
        Threshold = threshold;
        Source = source;
        _texture = texture;
    }

    public string Source { get; }
    /// <summary>1-255 for a stencil, 0 for a mask.</summary>
    public int Threshold { get; }
    /// <summary>Whether children are placed relative to the mask instead of the screen.</summary>
    public bool IsContainer { get; init; }

    /// <summary>
    /// How a point on the screen maps to the mask image: each coordinate is dot((x, y, 1), row).
    /// The fourth components switch the mask on and carry the threshold.
    /// </summary>
    public (Vector4 U, Vector4 V) GetScreenMapping(RenderContext rc)
    {
        DesignSize size = GetSize(rc);
        if (!TryGetScreenMatrix(rc, size, Pivot, out Matrix4x4 m)
            || !Matrix3x2.Invert(new Matrix3x2(m.M11, m.M12, m.M21, m.M22, m.M41, m.M42), out Matrix3x2 inverse))
        {
            // Nothing of the mask is on screen.
            return (new Vector4(0, 0, -1, 1), new Vector4(0, 0, -1, 1));
        }
        return (new Vector4(new Vector3(inverse.M11, inverse.M21, inverse.M31) / size.Width, 1),
            new Vector4(new Vector3(inverse.M12, inverse.M22, inverse.M32) / size.Height, Threshold / 255.0f));
    }

    string ISaveableEntity.SaveKind => EntityKind;

    void ISaveableEntity.Save(BinaryWriter writer)
    {
        writer.Write(Priority);
        writer.Write(Source);
        writer.Write(Threshold);
        writer.Write(IsContainer);
    }

    public static Entity Load(EntityName name, Entity parent, BinaryReader reader, ContentManager content)
    {
        int priority = reader.ReadInt32();
        string source = reader.ReadString();
        int threshold = reader.ReadInt32();
        bool container = reader.ReadBoolean();
        return content.RequestTexture(source) is { } texture
            ? new AlphaMask(name, parent, priority, source, texture, threshold) { IsContainer = container }
            : new BlankEntity(name, parent);
    }

    public Texture Resolve(RenderContext ctx) => ctx.Content.Get(_texture);

    public override DesignSize GetSize(RenderContext ctx)
        => ctx.Content.GetTextureSize(_texture).Reinterpret<DesignPixel>().ToFloatSize();

    public override void Dispose() => _texture.Dispose();
}

/// <summary>CreateEffect: filters everything drawn below it.</summary>
internal sealed class BackdropEffect : RenderItem, ISaveableEntity
{
    public const string EntityKind = "backdrop";

    private readonly DesignSize _size;
    private readonly float _curvature;
    private readonly float _distance;

    public BackdropEffect(EntityName name, Entity? parent, int priority, DesignSize size, string effect,
        float lensCurvature = 1000, float lensDistance = 10)
        : base(name, parent, priority)
    {
        _size = size;
        _curvature = lensCurvature;
        _distance = lensDistance;
        Effect = effect;
    }

    private bool IsLens => Effect.Equals("Lens", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Plain" is known, but shows what is below it unchanged.</summary>
    public static bool IsKnown(string effect)
        => ToneOf(effect) != 0 || effect.ToUpperInvariant() is "PLAIN" or "LENS";

    string ISaveableEntity.SaveKind => EntityKind;

    void ISaveableEntity.Save(BinaryWriter writer)
    {
        writer.Write(Priority);
        writer.Write(_size.Width);
        writer.Write(_size.Height);
        writer.Write(Effect);
        writer.Write(_curvature);
        writer.Write(_distance);
    }

    public static Entity Load(EntityName name, Entity parent, BinaryReader reader)
        => new BackdropEffect(name, parent, reader.ReadInt32(),
            new DesignSize(reader.ReadSingle(), reader.ReadSingle()), reader.ReadString(),
            reader.ReadSingle(), reader.ReadSingle());

    public string Effect { get; }

    /// <summary>The fx.frag tone for the effect name, 0 for effects without a filter.</summary>
    public static int ToneOf(string effect) => effect.ToUpperInvariant() switch
    {
        "MONOCHROME" => 1,
        "SEPIA" => 2,
        "NEGAPOSI" => 3,
        "KITANOBLUE" => 4,
        _ => 0
    };

    public override DesignSize GetSize(RenderContext ctx) => _size;

    public override void Render(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        int tone = ToneOf(Effect);
        if ((tone == 0 && !IsLens) || !rc.CanSampleBackdrop
            || !TryGetScreenMatrix(rc, _size, Pivot, out Matrix4x4 matrix))
        {
            return;
        }
        var quad = QuadPrimitive.Create(
            _size,
            matrix,
            Vector2.Zero, Vector2.One,
            new Vector4(1, 1, 1, Color.A));
        var parameters = new FxParams
        {
            Mode = new Vector4(tone, 0, 0, 1),
            Transition = new Vector4(0, 0, 0, 1)
        };
        if (IsLens)
        {
            // A flat lens (high curvature radius) bends little. The exact formula is unknown.
            float strength = Math.Clamp(_distance * 10 / Math.Max(_curvature, 1), 0, 0.9f);
            parameters.Distortion = new Vector4(
                (int)DistortionKind.Lens, strength, 0, _size.Width * Transform.Scale.X * rc.RenderScale / 2);
        }
        rc.MainBatch.PushFxQuad(quad, rc.WhiteTexture, null, null, parameters, BlendMode.Alpha, FilterMode);
    }
}
