using System.Diagnostics;
using NitroSharp.Graphics.Core;
using Veldrid;

namespace NitroSharp.Graphics;

internal sealed partial class DrawBatch
{
    /// <summary>Draws a quad with fx.frag.</summary>
    public void PushFxQuad(
        in QuadPrimitive quad,
        Texture texture,
        Texture? rule,
        Texture? alphaMask,
        FxParams parameters,
        BlendMode blendMode,
        FilterMode filterMode)
    {
        Debug.Assert(_commandList is not null);
        FxShaderResources resources = context.ShaderResources.Fx;
        bool overlay = blendMode == BlendMode.Overlay;
        bool sampleBackdrop = overlay || parameters.Transition.W > 0;
        Texture backdrop = context.WhiteTexture;
        if (sampleBackdrop && context.CanSampleBackdrop)
        {
            Flush();
            backdrop = context.Backdrop;
            _commandList.CopyTexture(Target.ColorTarget, backdrop);
        }
        parameters.Mode.Z = overlay && context.CanSampleBackdrop ? 1 : 0;
        parameters.Frame.X = context.GraphicsDevice.IsUvOriginTopLeft ? 0 : 1;
        parameters.Frame.Y = Target.Size.Height;
        UpdateBuffer(resources.Params, parameters);

        ViewProjection vp = Target.OrthoProjection;
        PushQuad(quad, resources.GetPipeline(blendMode),
            new ResourceBindings(
                new ResourceSetKey(vp.ResourceLayout, vp.Buffer.VdBuffer),
                new ResourceSetKey(resources.TextureLayout,
                    texture, backdrop, rule ?? context.WhiteTexture, context.GetSampler(filterMode)),
                new ResourceSetKey(resources.MaskLayout,
                    alphaMask ?? context.WhiteTexture, context.CustomSampler, resources.Params.VdBuffer)
            ),
            scissor: null);
    }
}
