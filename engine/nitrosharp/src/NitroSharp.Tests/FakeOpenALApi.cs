using System;
using System.Collections.Generic;
using NitroSharp.Media;
using NitroSharp.Media.OpenAL;

namespace NitroSharp.Tests;

/// <summary>
/// Deterministic stand-in for OpenAL Soft. Buffers "play" when the test says
/// so, which lets the streaming logic be checked without a device: queueing,
/// underrun restart, draining, sample-accurate elapsed time and device pause.
/// </summary>
internal sealed class FakeOpenALApi : IOpenALApi
{
    private sealed class Source
    {
        public readonly Queue<uint> Queued = new();
        public readonly Dictionary<uint, int> BufferFrames = new();
        public int State = (int)OpenALSourceState.Initial;
        public float Gain = 1.0f;
        public bool Looping;
        public int SampleOffset;
        public int ProcessedPending;
        public float Pitch = 1.0f;
        public float PositionX;
        public uint EffectSlot;
        public float DryGain = 1.0f;
    }

    private readonly Dictionary<uint, Source> _sources = [];
    private readonly Dictionary<uint, int> _bufferFrames = [];
    private uint _nextHandle = 1;

    public bool IsAvailable => true;
    public bool DevicePauseSupported { get; set; }
    public int DevicePauses { get; private set; }
    public int DeviceResumes { get; private set; }

    public IReadOnlyCollection<uint> SourceHandles => _sources.Keys;

    public uint CreateSource()
    {
        uint handle = _nextHandle++;
        _sources[handle] = new Source();
        return handle;
    }

    public void DeleteSource(uint source) => _sources.Remove(source);

    public uint CreateBuffer()
    {
        uint handle = _nextHandle++;
        _bufferFrames[handle] = 0;
        return handle;
    }

    public void DeleteBuffer(uint buffer) => _bufferFrames.Remove(buffer);

    public void BufferData(uint buffer, byte[] data, int format, int sampleRate)
    {
        int channels = format == (int)OpenALFormat.Mono16 ? 1 : 2;
        _bufferFrames[buffer] = data.Length / (2 * channels);
    }

    public void QueueBuffer(uint source, uint buffer)
    {
        Source s = _sources[source];
        s.Queued.Enqueue(buffer);
        s.BufferFrames[buffer] = _bufferFrames[buffer];
        if (s.State != (int)OpenALSourceState.Playing && s.State != (int)OpenALSourceState.Paused)
        {
            s.State = (int)OpenALSourceState.Playing;
        }
    }

    public uint UnqueueBuffer(uint source)
    {
        Source s = _sources[source];
        uint buffer = s.Queued.Dequeue();
        s.BufferFrames.Remove(buffer);
        if (s.Queued.Count == 0 && s.ProcessedPending == 0)
        {
            s.State = (int)OpenALSourceState.Stopped;
        }
        return buffer;
    }

    public void SetLooping(uint source, bool looping) => _sources[source].Looping = looping;

    public void SetGain(uint source, float gain) => _sources[source].Gain = gain;

    public void SetPitch(uint source, float pitch) => _sources[source].Pitch = pitch;

    public void SetPosition(uint source, float x, float y, float z) => _sources[source].PositionX = x;

    public bool EffectsSupported { get; set; } = true;
    public Dictionary<uint, AudioEffect> EffectSlots { get; } = [];

    public uint CreateEffectSlot(AudioEffect effect)
    {
        if (!EffectsSupported) { return 0; }
        EffectSlots[_nextHandle] = effect;
        return _nextHandle++;
    }

    public void DeleteEffectSlot(uint slot)
    {
        // As in OpenAL: a slot in use cannot be deleted.
        foreach (Source source in _sources.Values)
        {
            if (source.EffectSlot == slot) { throw new InvalidOperationException("slot in use"); }
        }
        EffectSlots.Remove(slot);
    }

    public void SetEffectSlot(uint source, uint slot, float dryGain)
        => (_sources[source].EffectSlot, _sources[source].DryGain) = (slot, dryGain);

    public (uint Slot, float DryGain) EffectOf(uint source)
        => (_sources[source].EffectSlot, _sources[source].DryGain);

    public void Play(uint source) => _sources[source].State = (int)OpenALSourceState.Playing;

    public void Pause(uint source)
    {
        Source s = _sources[source];
        if (s.State == (int)OpenALSourceState.Playing)
        {
            s.State = (int)OpenALSourceState.Paused;
        }
    }

    public void Stop(uint source) => _sources[source].State = (int)OpenALSourceState.Stopped;

    public int GetState(uint source) => _sources[source].State;

    public int GetProcessedBuffers(uint source) => _sources[source].ProcessedPending;

    public int GetQueuedBuffers(uint source) => _sources[source].Queued.Count;

    public int GetSampleOffset(uint source) => _sources[source].SampleOffset;

    public bool PauseDevice()
    {
        if (!DevicePauseSupported) { return false; }
        DevicePauses++;
        return true;
    }

    public bool ResumeDevice()
    {
        if (!DevicePauseSupported) { return false; }
        DeviceResumes++;
        return true;
    }

    // --- test control -----------------------------------------------------

    public float GainOf(uint source) => _sources[source].Gain;

    public float PitchOf(uint source) => _sources[source].Pitch;

    public float PositionXOf(uint source) => _sources[source].PositionX;

    public int StateOf(uint source) => _sources[source].State;

    public int QueuedOf(uint source) => _sources[source].Queued.Count;

    public int SampleOffsetOf(uint source) => _sources[source].SampleOffset;

    public void SetSampleOffset(uint source, int offset) => _sources[source].SampleOffset = offset;

    /// <summary>Marks the oldest queued buffer as fully played.</summary>
    public void CompleteOneBuffer(uint source)
    {
        Source s = _sources[source];
        if (s.Queued.Count > 0) { s.ProcessedPending++; }
    }

    public void CompleteAllBuffers(uint source)
    {
        Source s = _sources[source];
        s.ProcessedPending += s.Queued.Count;
        s.State = (int)OpenALSourceState.Stopped;
    }

    /// <summary>Drops every queued buffer without counting them as played.</summary>
    public void DropAll(uint source)
    {
        Source s = _sources[source];
        s.Queued.Clear();
        s.BufferFrames.Clear();
        s.ProcessedPending = 0;
        s.State = (int)OpenALSourceState.Stopped;
    }
}
