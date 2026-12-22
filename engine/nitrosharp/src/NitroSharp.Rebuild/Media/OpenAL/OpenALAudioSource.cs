using System;
using System.Buffers;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;
using OpenAL;

namespace NitroSharp.Media.OpenAL
{
    /// <summary>
    /// Streams PCM from a pipe into an OpenAL source using a small ring of
    /// buffers. The consumer task is the only writer while it runs; pause,
    /// resume and teardown take the same lock as the queueing path.
    /// </summary>
    internal sealed class OpenALAudioSource : AudioSource
    {
        private const int BytesPerSample = AudioDevice.BitDepth / 8;

        private readonly OpenALAudioDevice _device;
        private readonly int _frameBytes;
        private readonly int _bufferSize;
        private readonly uint[] _buffers;
        private readonly bool[] _bufferQueued;

        private readonly object _sync = new();
        private uint _source;

        private CancellationTokenSource? _cts;
        private Task? _consumeTask;
        private volatile bool _isPlaying;
        private volatile bool _isPaused;
        private volatile float _volume = 1.0f;
        private long _samplesQueued;
        private long _samplesProcessed;

        public OpenALAudioSource(OpenALAudioDevice device, int bufferSize, int bufferCount)
        {
            _device = device;
            int channelCount = device.AudioParameters.ChannelCount;
            _frameBytes = BytesPerSample * channelCount;
            _bufferSize = Math.Max(_frameBytes, bufferSize / _frameBytes * _frameBytes);
            _buffers = new uint[Math.Max(1, bufferCount)];
            _bufferQueued = new bool[_buffers.Length];

            AL10.alGenSources(1, out _source);
            CheckError("alGenSources");
            AL10.alGenBuffers(_buffers.Length, _buffers);
            CheckError("alGenBuffers");
            AL10.alSourcei(_source, AL10.AL_LOOPING, 0);
            AL10.alSourcef(_source, AL10.AL_GAIN, _volume);
        }

        private int Format => _device.AudioParameters.ChannelLayout == ChannelLayout.Mono
            ? AL10.AL_FORMAT_MONO16
            : AL10.AL_FORMAT_STEREO16;

        private int SampleRate => (int)_device.AudioParameters.SampleRate;

        public override bool IsPlaying => _isPlaying;

        public override double SecondsElapsed
            => Math.Max(0, _samplesProcessed) / (double)SampleRate;

        public override float Volume
        {
            get => _volume;
            set
            {
                _volume = value;
                if (_source != 0)
                {
                    AL10.alSourcef(_source, AL10.AL_GAIN, value);
                }
            }
        }

        public override ReadOnlySpan<short> GetCurrentBuffer()
        {
            // OpenAL does not hand back decoded samples. The game only uses this
            // for a voice amplitude meter, which stays at rest instead of
            // pretending to have audio data.
            return default;
        }

        public override void Play(PipeReader audioData)
        {
            Task? previous;
            CancellationTokenSource cts;
            lock (_sync)
            {
                previous = _consumeTask;
                StopLocked();
                _cts = cts = new CancellationTokenSource();
                _samplesQueued = 0;
                _samplesProcessed = 0;
                _isPaused = false;
                _isPlaying = true;
                PipeReader reader = audioData;
                CancellationToken token = cts.Token;
                _consumeTask = Task.Run(() => ConsumeLoop(reader, token));
            }
            previous?.Wait(TimeSpan.FromMilliseconds(200));
        }

        public override void Pause()
        {
            lock (_sync)
            {
                if (_source == 0 || !_isPlaying) { return; }
                AL10.alSourcePause(_source);
                _isPaused = true;
            }
        }

        public override void Resume()
        {
            lock (_sync)
            {
                if (_source == 0 || !_isPlaying) { return; }
                _isPaused = false;
                AL10.alSourcePlay(_source);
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
                AL10.alSourceStop(_source);
                UnqueueAllLocked();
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
                AL10.alSourceStop(_source);
                UnqueueAllLocked();
            }
        }

        private void UnqueueAllLocked()
        {
            if (_source == 0) { return; }
            AL10.alGetSourcei(_source, AL10.AL_BUFFERS_QUEUED, out int queued);
            for (int i = 0; i < queued; i++)
            {
                uint ignored = 0;
                AL10.alSourceUnqueueBuffers(_source, 1, ref ignored);
            }
            Array.Clear(_bufferQueued);
            _samplesQueued = _samplesProcessed;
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

                    if (result.IsCompleted) { break; }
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

        private async Task QueueAsync(ReadOnlySequence<byte> chunk, int length, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int slot;
                lock (_sync)
                {
                    if (token.IsCancellationRequested) { return; }
                    ReclaimLocked();
                    slot = FindFreeSlot();
                    if (slot >= 0)
                    {
                        byte[] samples = chunk.Slice(0, length).ToArray();
                        uint buffer = _buffers[slot];
                        AL10.alBufferData(buffer, Format, samples, samples.Length, SampleRate);
                        AL10.alSourceQueueBuffers(_source, 1, [buffer]);
                        _bufferQueued[slot] = true;
                        _samplesQueued += length / _frameBytes;
                        AL10.alGetSourcei(_source, AL10.AL_SOURCE_STATE, out int state);
                        if (!_isPaused && state != AL10.AL_PLAYING)
                        {
                            AL10.alSourcePlay(_source);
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

        private void ReclaimLocked()
        {
            AL10.alGetSourcei(_source, AL10.AL_BUFFERS_PROCESSED, out int processed);
            for (int i = 0; i < processed; i++)
            {
                uint buffer = 0;
                AL10.alSourceUnqueueBuffers(_source, 1, ref buffer);
                int slot = Array.IndexOf(_buffers, buffer);
                if (slot >= 0)
                {
                    _bufferQueued[slot] = false;
                    _samplesProcessed += _bufferSize / _frameBytes;
                }
            }
        }

        private static void CheckError(string operation)
        {
            int error = AL10.alGetError();
            if (error != 0)
            {
                throw new InvalidOperationException($"{operation} failed with AL error 0x{error:X4}");
            }
        }

        public override ValueTask DisposeAsync()
        {
            Task? consume;
            lock (_sync)
            {
                consume = _consumeTask;
                StopLocked();
                _consumeTask = null;
            }

            try
            {
                consume?.Wait(TimeSpan.FromMilliseconds(500));
            }
            catch (AggregateException)
            {
            }

            lock (_sync)
            {
                if (_source == 0) { return default; }
                AL10.alDeleteSources(1, ref _source);
                _source = 0;
                AL10.alDeleteBuffers(_buffers.Length, _buffers);
            }
            return default;
        }
    }
}
