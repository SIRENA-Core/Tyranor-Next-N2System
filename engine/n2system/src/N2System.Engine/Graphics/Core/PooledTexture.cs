using System;
using N2System.Utilities;
using Veldrid;

namespace N2System.Graphics.Core;

internal readonly struct PooledTexture(ResourcePool<Texture> pool, Texture texture) : IDisposable
{
    public Texture Get() => texture;

    public void Dispose()
    {
        pool.Return(texture);
    }
}
