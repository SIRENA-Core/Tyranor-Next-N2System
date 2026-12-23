using System;
using System.Buffers;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

namespace NitroSharp.Media.OpenAL
{
    /// <summary>
    /// Streams PCM from a pipe into an OpenAL source using a ring of buffers.
    /// Playback only ends when the source has actually drained (AL_STOPPED with
    /// no queued buffers), not when the producer runs out of data, otherwise
    /// short sound effects would be collected while still audible.
    /// </summary>
    internal sealed class OpenALAudioSource : AudioSource
    {
        private const int BytesPerSample = AudioDevice.BitDepth / 8;

        private readonly IOpenALApi _al;
        private readonly int _frameBytes;
        private readonly int _bufferSize;
        private readonly uint[] _buffers;
        private readonly int[] _bufferFrames;
        private readonly bool[] _bufferQueued;
        private readonly int _sampleRate;

        private readonly object _sync = new();
        private uint _source;

        private CancellationTokenSource? _cts;
        private Task? _consumeTask;
        private Task? _pumpTask;
        private volatile bool _isPlaying;
        private volatile bool _isPaused;
        private volatile bool _devicePaused;
        private float _logicalVolume = 1.0f;
        private float _playbackRate = 1.0f;
        private float _pan;
        private AudioEffect? _effect;
        private uint _effectSlot;
        private float _systemVolume = 1.0f;
        private float _gain = 1.0f;

        // Frames fully played out, in source order. A buffer that was queued
        // contributes only after it has been processed (or was never played).
        private long _framesPlayed;
        private long _framesQueued;
        private bool _producerDone;
        private bool _drained;

        public OpenALAudioSource(IOpenALApi al, int sampleRate, int channelCount, int bufferSize, int bufferCount)
        {
            _al = al;
            _sampleRate = sampleRate;
            _frameBytes = BytesPerSample * channelCount;
            _bufferSize = Math.Max(_frameBytes, bufferSize / _frameBytes * _frameBytes);
            _buffers = new uint[Math.Max(1, bufferCount)];
            _bufferFrames = new int[_buffers.Length];
            _bufferQueued = new bool[_buffers.Length];

            _source = al.CreateSource();
            for (int i = 0; i < _buffers.Length; i++)
            {
                _buffers[i] = al.CreateBuffer();
            }
            al.SetLooping(_source, false);
            al.SetGain(_source, _gain);
            // Relative coordinates so panning does not depend on a listener.
            al.SetPosition(_source, 0.0f, 0.0f, 0.0f);
        }

        private OpenALFormat Format
            => _frameBytes == BytesPerSample ? OpenALFormat.Mono16 : OpenALFormat.Stereo16;

        public override bool IsPlaying => _isPlaying;

        public override double SecondsElapsed
        {
            get
            {
                lock (_sync)
                {
                    return (_framesPlayed + CurrentBufferProgress()) / (double)_sampleRate;
                }
            }
        }

        /// <summary>
        /// Playback position inside the buffer that is currently sounding. A
        /// paused source keeps its offset, so elapsed time must not jump back.
        /// </summary>
        private int CurrentBufferProgress()
        {
            if (_source == 0 || !_isPlaying) { return 0; }
            int offset = _al.GetSampleOffset(_source);
            return offset > 0 ? offset : 0;
        }

        public override float PlaybackRate
        {
            get => _playbackRate;
            set
            {
                _playbackRate = Math.Clamp(value, 0.1f, 4.0f);
                lock (_sync)
                {
                    if (_source != 0) { _al.SetPitch(_source, _playbackRate); }
                }
            }
        }

        /// <remarks>
        /// OpenAL only spatialises mono buffers, and the engine resamples every
        /// stream to the stereo output layout, so this has no audible effect
        /// there. The shipped scripts only ever pass 0; a real stereo balance
        /// would have to be mixed into the samples.
        /// </remarks>
        public override float Pan
        {
            get => _pan;
            set
            {
                _pan = Math.Clamp(value, -1.0f, 1.0f);
                lock (_sync)
                {
                    if (_source != 0) { _al.SetPosition(_source, _pan, 0.0f, 0.0f); }
                }
            }
        }

        public override AudioEffect? Effect
        {
            get => _effect;
            set
            {
                lock (_sync)
                {
                    if (Equals(value, _effect)) { return; }
                    _effect = value;
                    ReleaseEffectLocked();
                    if (value is null || _source == 0) { return; }
                    _effectSlot = _al.CreateEffectSlot(value);
                    if (_effectSlot != 0) { _al.SetEffectSlot(_source, _effectSlot, value.DryGain); }
                }
            }
        }

        // A slot cannot be deleted while a source still feeds it.
        private void ReleaseEffectLocked()
        {
            if (_effectSlot == 0) { return; }
            _al.SetEffectSlot(_source, 0, 1.0f);
            _al.DeleteEffectSlot(_effectSlot);
            _effectSlot = 0;
        }

        public override float Volume
        {
            get => _logicalVolume;
            set
            {
                _logicalVolume = Math.Clamp(value, 0.0f, 1.0f);
                ApplyGain();
            }
        }

        /// <summary>
        /// Per-kind system volume (0..1) from the config screen, multiplied into
        /// the logical volume. Kept separate so a fade starts from the script
        /// value rather than the already-scaled gain.
        /// </summary>
        public float SystemVolume
        {
            get => _systemVolume;
            set
            {
                float clamped = Math.Clamp(value, 0.0f, 1.0f);
                if (Math.Abs(clamped - _systemVolume) < 0.0001f) { return; }
                _systemVolume = clamped;
                ApplyGain();
            }
        }

        public float Gain => _gain;

        public override void ResetForReuse()
        {
            base.ResetForReuse();
            SystemVolume = 1.0f;
        }

        private void ApplyGain()
        {
            float gain = _logicalVolume * _systemVolume;
            if (Math.Abs(gain - _gain) < 0.0001f) { return; }
            _gain = gain;
            lock (_sync)
            {
                if (_source != 0) { _al.SetGain(_source, gain); }
            }
        }

        public override ReadOnlySpan<short> GetCurrentBuffer() => default;

        public override void Play(PipeReader audioData)
        {
            Task? previous;
            lock (_sync)
            {
                BeginPlay();
                previous = _consumeTask;
                StopLocked();
                _cts = new CancellationTokenSource();
                _framesPlayed = 0;
                _framesQueued = 0;
                _producerDone = false;
                _drained = false;
                _isPaused = false;
                _isPlaying = true;
                PipeReader reader = audioData;
                CancellationToken token = _cts.Token;
                _pumpTask = Task.Run(() => PumpLoop(token));
                _consumeTask = Task.Run(() => ConsumeLoop(reader, token));
            }
            previous?.Wait(TimeSpan.FromMilliseconds(200));
        }

        public override void Pause()
        {
            lock (_sync)
            {
                if (_source == 0 || !_isPlaying || _isPaused) { return; }
                _al.Pause(_source);
                _isPaused = true;
            }
        }

        public override void Resume()
        {
            lock (_sync)
            {
                if (_source == 0 || !_isPlaying || !_isPaused) { return; }
                _isPaused = false;
                if (!_devicePaused) { _al.Play(_source); }
            }
        }

        public override void Stop()
        {
            lock (_sync)
            {
                StopLocked();
            }
        }

        public override void FlushBuffers()
        {
            lock (_sync)
            {
                if (_source == 0) { return; }
                _al.Stop(_source);
                UnqueueAllLocked();
            }
        }

        /// <summary>
        /// Stops output while the app is in the background. Returns true when the
        /// source was actually playing, so resume only restores those.
        /// </summary>
        internal bool SuspendForDevice()
        {
            lock (_sync)
            {
                if (!_isPlaying || _isPaused) { return false; }
                _devicePaused = true;
                if (_source != 0) { _al.Pause(_source); }
                return true;
            }
        }

        internal void ResumeFromDevice(bool wasPlaying)
        {
            lock (_sync)
            {
                _devicePaused = false;
                if (!wasPlaying || !_isPlaying) { return; }
                if (_source != 0) { _al.Play(_source); }
            }
        }

        private void StopLocked()
        {
            _isPlaying = false;
            _isPaused = false;
            _cts?.Cancel();
            _cts = null;

            if (_source != 0)
            {
                _al.Stop(_source);
                UnqueueAllLocked();
            }
        }

        private void UnqueueAllLocked()
        {
            if (_source == 0) { return; }
            int queued = _al.GetQueuedBuffers(_source);
            for (int i = 0; i < queued; i++)
            {
                uint buffer = _al.UnqueueBuffer(_source);
                int slot = Array.IndexOf(_buffers, buffer);
                if (slot >= 0) { _bufferQueued[slot] = false; }
            }
            Array.Clear(_bufferQueued);
        }

        /// <summary>
        /// Reclaims finished buffers and detects the real end of playback. It
        /// runs independently of the reader because a blocking read would
        /// otherwise stall reclamation (and with it elapsed time and underrun
        /// recovery) whenever the producer is idle.
        /// </summary>
        private async Task PumpLoop(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    if (AdvancePlayback(token)) { return; }
                    await Task.Delay(5, token);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task ConsumeLoop(PipeReader reader, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    ReadResult result = await reader.ReadAsync(token);
                    ReadOnlySequence<byte> buffer = result.Buffer;
                    long consumed = 0;
                    try
                    {
                        while (consumed < buffer.Length && !token.IsCancellationRequested)
                        {
                            int length = (int)Math.Min(buffer.Length - consumed, _bufferSize);
                            length -= length % _frameBytes;
                            if (length < _frameBytes) { break; }

                            ReadOnlySequence<byte> chunk = buffer.Slice(consumed, length);
                            await QueueAsync(chunk, length, token);
                            consumed += length;
                        }
                    }
                    finally
                    {
                        reader.AdvanceTo(buffer.GetPosition(consumed), buffer.End);
                    }

                    // The producer is done. The pump keeps running so the queued
                    // tail is still played out before playback is declared over.
                    if (result.IsCompleted)
                    {
                        lock (_sync) { _producerDone = true; }
                        await Task.Delay(Timeout.Infinite, token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                // Audio never takes the game down; a broken stream just stops.
            }
            finally
            {
                lock (_sync)
                {
                    if (_cts is not null && _cts.Token == token)
                    {
                        _isPlaying = false;
                    }
                }
            }
        }

        /// <summary>
        /// Reclaims finished buffers and decides whether playback has really
        /// ended. Returns true once the source is stopped and drained.
        /// </summary>
        private bool AdvancePlayback(CancellationToken token)
        {
            lock (_sync)
            {
                if (token.IsCancellationRequested || !_isPlaying) { return true; }
                ReclaimLocked();

                int queued = _al.GetQueuedBuffers(_source);
                int state = _source == 0 ? (int)OpenALSourceState.Stopped : _al.GetState(_source);
                if (state == (int)OpenALSourceState.Playing || state == (int)OpenALSourceState.Paused)
                {
                    // Still sounding: the queued tail counts as pending.
                    _drained = false;
                    return false;
                }

                if (queued > 0)
                {
                    // Underrun: restart so the remaining tail is still heard.
                    if (!_isPaused && !_devicePaused)
                    {
                        _al.Play(_source);
                    }
                    return false;
                }

                // Playback is only over once the producer has stopped AND the
                // queued tail has drained. Before the first buffer arrives the
                // source is idle, which must not count as "finished".
                if (!_producerDone) { return false; }

                _drained = true;
                _isPlaying = false;
                return true;
            }
        }

        private async Task QueueAsync(ReadOnlySequence<byte> chunk, int length, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int slot;
                lock (_sync)
                {
                    if (token.IsCancellationRequested || !_isPlaying) { return; }
                    ReclaimLocked();
                    slot = FindFreeSlot();
                    if (slot >= 0)
                    {
                        byte[] samples = chunk.Slice(0, length).ToArray();
                        int frames = length / _frameBytes;
                        uint buffer = _buffers[slot];
                        _al.BufferData(buffer, samples, (int)Format, _sampleRate);
                        _al.QueueBuffer(_source, buffer);
                        _bufferQueued[slot] = true;
                        _bufferFrames[slot] = frames;
                        _framesQueued += frames;

                        if (!_isPaused && !_devicePaused
                            && _al.GetState(_source) != (int)OpenALSourceState.Playing)
                        {
                            _al.Play(_source);
                        }
                        return;
                    }
                }

                await Task.Delay(5, token);
            }
        }

        private int FindFreeSlot()
        {
            for (int i = 0; i < _bufferQueued.Length; i++)
            {
                if (!_bufferQueued[i]) { return i; }
            }
            return -1;
        }

        /// <summary>
        /// Unqueues processed buffers in queue order and counts their real frame
        /// counts, so elapsed time matches the decoded stream rather than the
        /// nominal buffer size.
        /// </summary>
        private void ReclaimLocked()
        {
            int processed = _al.GetProcessedBuffers(_source);
            for (int i = 0; i < processed; i++)
            {
                uint buffer = _al.UnqueueBuffer(_source);
                int slot = Array.IndexOf(_buffers, buffer);
                if (slot < 0) { continue; }
                if (_bufferQueued[slot])
                {
                    _framesPlayed += _bufferFrames[slot];
                    _bufferQueued[slot] = false;
                    _bufferFrames[slot] = 0;
                }
            }
        }

        public override ValueTask DisposeAsync()
        {
            Task? consume;
            Task? pump;
            lock (_sync)
            {
                consume = _consumeTask;
                pump = _pumpTask;
                StopLocked();
                _consumeTask = null;
                _pumpTask = null;
            }

            try
            {
                Task.WaitAll([consume ?? Task.CompletedTask, pump ?? Task.CompletedTask],
                    TimeSpan.FromMilliseconds(500));
            }
            catch (AggregateException)
            {
            }

            lock (_sync)
            {
                if (_source == 0) { return default; }
                ReleaseEffectLocked();
                _al.DeleteSource(_source);
                _source = 0;
                foreach (uint buffer in _buffers)
                {
                    _al.DeleteBuffer(buffer);
                }
            }
            return default;
        }
    }
}
