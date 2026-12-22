using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>A captured frame shared by an image and the sprites made from it.</summary>
internal sealed class SharedTexture(Texture texture)
{
    private int _references = 1;

    public Texture Texture { get; } = texture;

    public SharedTexture Retain()
    {
        _references++;
        return this;
    }

    public void Release()
    {
        if (--_references == 0) { Texture.Dispose(); }
    }
}
