using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using NitroSharp.Graphics.Core;
using NitroSharp.Media;
using NitroSharp.NsScript;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>
/// A decoded movie rendered straight into the main batch. Video frames arrive
/// from FFmpeg on worker threads and are copied to the device on the engine
/// thread during Render, which is the only place the command list is valid.
/// </summary>
internal sealed class Video : RenderItem, IVolumeTarget, IMediaEntity
{
    private readonly bool _enableAlpha;
    private readonly PooledAudioSource _audioSource;
    private VolumeAnimation? _volumeAnimation;
    private bool _playbackStarted;
    private bool _disposed;
    private bool _suspended;
    private bool _scriptPaused;

    public Video(
        EntityName name,
        Entity? parent,
        int priority,
        RenderContext renderContext,
        AudioContext audioContext,
        Stream stream,
        bool alpha,
        ZeroLog.Log log)
        : base(name, parent, priority)
    {
        _enableAlpha = alpha;
        Log = log;
        _audioSource = audioContext.RentAudioSource();
        try
        {
            Stream = new MediaStream(
                stream,
                renderContext.GraphicsDevice,
                _audioSource.Value,
                audioContext.Device.AudioParameters);
        }
        catch
        {
            stream.Dispose();
            _audioSource.Dispose();
            throw;
        }

        Color = RgbaFloat.White;
    }

    public MediaStream Stream { get; }

    public bool IsMediaPlaying => Stream.IsPlaying;

    public bool IsMediaFinished => !_scriptPaused && !IsMediaPlaying;

    public bool IsLooping => Stream.Looping;

    public override bool IsBusy
        => base.IsBusy || _volumeAnimation is not null || (IsMediaPlaying && !Stream.Looping);
    public ZeroLog.Log Log { get; }

    /// <summary>
    /// Full-screen movies are scaled to the design resolution preserving aspect
    /// ratio; the source is not necessarily 1024x576.
    /// </summary>
    public bool FitToDesignResolution { get; set; }

    public override DesignSize GetSize(RenderContext ctx)
    {
        TextureSizeU resolution = Stream.VideoResolution;
        uint sourceWidth = resolution.Width;
        uint sourceHeight = _enableAlpha ? resolution.Height / 2 : resolution.Height;
        if (sourceWidth == 0 || sourceHeight == 0)
        {
            return DesignSize.Zero;
        }

        if (!FitToDesignResolution)
        {
            return new DesignSize(sourceWidth, sourceHeight);
        }

        DesignSize design = ctx.DesignResolution.ToFloatSize();
        float scale = MathF.Min(design.Width / sourceWidth, design.Height / sourceHeight);
        return new DesignSize(sourceWidth * scale, sourceHeight * scale);
    }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        _volumeAnimation?.Update(ctx.DeltaTime);
        if (_volumeAnimation is { HasCompleted: true })
        {
            _volumeAnimation = null;
        }
    }

    public override void Render(GameContext ctx)
    {
        if (!Stream.IsPlaying) { return; }

        RenderContext renderContext = ctx.RenderContext;
        if (Stream.GetNextFrame(out YCbCrFrame frame))
        {
            _playbackStarted = true;
            using (frame)
            {
                CommandList commandList = renderContext.CommandListPool.Rent();
                commandList.Begin();
                frame.CopyToDeviceMemory(commandList);
                commandList.End();
                renderContext.GraphicsDevice.SubmitCommands(commandList);
                renderContext.CommandListPool.Return(commandList);
            }
        }

        if (!_playbackStarted) { return; }

        (Texture luma, Texture chroma) = Stream.VideoFrames.GetDeviceTextures();
        VideoShaderResources shaderResources = renderContext.ShaderResources.Video;
        DesignSize size = GetSize(renderContext);
        if (!TryGetScreenMatrix(renderContext, size, Pivot, out Matrix4x4 transform)) { return; }
        QuadPrimitive quad = QuadPrimitive.Create(
            size,
            transform,
            Vector2.Zero,
            Vector2.One,
            Color.ToVector4()
        );

        renderContext.MainBatch.UpdateBuffer(
            shaderResources.EnableAlphaBuffer,
            _enableAlpha ? Vector4.One : Vector4.Zero
        );
        renderContext.MainBatch.PushQuad(
            quad,
            shaderResources.GetPipeline(BlendMode),
            new ResourceBindings(
                new ResourceSetKey(renderContext.OrthoProjection.ResourceLayout, renderContext.OrthoProjection.Buffer.VdBuffer),
                new ResourceSetKey(
                    shaderResources.InputLayout,
                    luma,
                    chroma,
                    renderContext.GetSampler(FilterMode.Linear)
                ),
                new ResourceSetKey(shaderResources.ParamLayout, shaderResources.EnableAlphaBuffer.VdBuffer)
            ),
            scissor: null
        );
    }

    public void AnimateVolume(float target, TimeSpan duration)
    {
        float clamped = Math.Clamp(target, 0.0f, 1.0f);
        if (duration > TimeSpan.Zero)
        {
            _volumeAnimation = new VolumeAnimation(this, Volume, clamped, duration, NsEaseFunction.Linear);
        }
        else
        {
            _volumeAnimation = null;
            Volume = clamped;
        }
    }

    public float Volume
    {
        get => _audioSource.Value.Volume;
        set => _audioSource.Value.Volume = Math.Clamp(value, 0.0f, 1.0f);
    }

    public void Stop()
    {
        _scriptPaused = false;
        Stream.Stop();
    }

    public void Pause()
    {
        _scriptPaused = true;
        Stream.Pause();
    }

    public void Resume()
    {
        _scriptPaused = false;
        Stream.Resume();
    }

    public void SuspendMedia()
    {
        if (_suspended || !Stream.IsPlaying || _scriptPaused) { return; }
        _suspended = true;
        Stream.Pause();
    }

    public void ResumeMedia()
    {
        if (!_suspended) { return; }
        _suspended = false;
        if (!_scriptPaused) { Stream.Resume(); }
    }

    public override bool Request(NsEntityAction action)
    {
        // Stop, Pause and Resume also mean the motion of the picture, which the base class handles.
        bool handled = base.Request(action);
        switch (action)
        {
            case NsEntityAction.Play:
                Stream.Start();
                return true;
            case NsEntityAction.Stop:
                Stop();
                return true;
            case NsEntityAction.Pause:
                Pause();
                return true;
            case NsEntityAction.Suspend:
            case NsEntityAction.EntrustSuspend:
                // Whether playback has to stop while the game is not in front. The host always
                // does that; the end roll sends this to a song that must be heard.
                return true;
            case NsEntityAction.Resume:
                Resume();
                return true;
            default:
                return handled;
        }
    }

    public override void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Stream.Dispose();

        // Same rule as Sound: hand the source back only after the decoder has
        // finished, so a late teardown cannot stop the next playback.
        Task disposal = Stream.DisposalTask;
        if (disposal.IsCompleted)
        {
            _audioSource.Dispose();
            return;
        }

        disposal.ContinueWith(
            _ => _audioSource.Dispose(),
            TaskContinuationOptions.ExecuteSynchronously);
    }
}
