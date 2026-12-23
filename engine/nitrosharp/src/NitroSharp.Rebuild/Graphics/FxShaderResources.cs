using System;
using System.Numerics;
using System.Runtime.InteropServices;
using NitroSharp.Graphics.Core;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>Uniforms of fx.frag, see there for the meaning of each component.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FxParams
{
    public Vector4 Mode;
    public Vector4 Transition;
    public Vector4 MaskU;
    public Vector4 MaskV;
    public Vector4 Frame;
    public Vector4 Distortion;
    public Vector4 RuleArea;
}

internal sealed class FxShaderResources : IDisposable
{
    private readonly Pipeline[] _pipelines = new Pipeline[Enum.GetValues<BlendMode>().Length];

    public FxShaderResources(
        GraphicsDevice graphicsDevice,
        ShaderLibrary shaderLibrary,
        in OutputDescription outputDescription,
        ResourceLayout viewProjectionLayout)
    {
        ResourceFactory factory = graphicsDevice.ResourceFactory;
        static ResourceLayoutElementDescription element(string name, ResourceKind kind)
            => new(name, kind, ShaderStages.Fragment);

        TextureLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            element("Texture", ResourceKind.TextureReadOnly),
            element("Backdrop", ResourceKind.TextureReadOnly),
            element("Rule", ResourceKind.TextureReadOnly),
            element("Sampler", ResourceKind.Sampler)));
        MaskLayout = factory.CreateResourceLayout(new ResourceLayoutDescription(
            element("AlphaMask", ResourceKind.TextureReadOnly),
            element("MaskSampler", ResourceKind.Sampler),
            element("Params", ResourceKind.UniformBuffer)));

        (Shader vs, Shader fs) = shaderLibrary.LoadShaderSet("fx");
        var shaders = new ShaderSetDescription([QuadVertex.LayoutDescription], [vs, fs]);
        foreach (BlendMode mode in Enum.GetValues<BlendMode>())
        {
            var pipeline = new GraphicsPipelineDescription(
                ShaderResources.Blend(mode == BlendMode.Overlay ? BlendMode.Alpha : mode),
                DepthStencilStateDescription.Disabled,
                RasterizerStateDescription.CullNone,
                PrimitiveTopology.TriangleList,
                shaders,
                [viewProjectionLayout, TextureLayout, MaskLayout],
                outputDescription);
            _pipelines[(int)mode] = factory.CreateGraphicsPipeline(in pipeline);
        }

        Params = new GpuBuffer<FxParams>(graphicsDevice, BufferUsage.UniformBuffer, default(FxParams));
    }

    public ResourceLayout TextureLayout { get; }
    public ResourceLayout MaskLayout { get; }
    public GpuBuffer<FxParams> Params { get; }

    public Pipeline GetPipeline(BlendMode mode) => _pipelines[(int)mode];

    public void Dispose()
    {
        foreach (Pipeline pipeline in _pipelines) { pipeline.Dispose(); }
        TextureLayout.Dispose();
        MaskLayout.Dispose();
        Params.Dispose();
    }
}
