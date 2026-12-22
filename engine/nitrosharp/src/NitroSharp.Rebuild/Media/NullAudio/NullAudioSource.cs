using System;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

namespace NitroSharp.Media.NullAudio
{
    /// <summary>
    /// Silent backend that still advances playback time. Games wait on
    /// WaitPlay/RemainTime even when no device is available, so the source has
    /// to consume the stream and report a plausible elapsed time instead of
    /// hanging the script thread forever.
    /// </summary>
    internal sealed class NullAudioSource : AudioSource
    {
        private const int BytesPerSample = AudioDevice.BitDepth / 8;

        private readonly int _frameBytes;
        private readonly uint _sampleRate;
        private readonly Stopwatch _clock = new();

        private readonly object _sync = new();
        private CancellationTokenSource? _cts;
        private Task? _consumeTask;
        private double _pausedAt;
        private double _pausedTotal;
        private volatile bool _isPlaying;
        private volatile bool _isPaused;
        private volatile float _volume = 1.0f;

        public NullAudioSource(uint sampleRate = 44100, int channelCount = 2)
        {
            _sampleRate = sampleRate;
            _frameBytes = BytesPerSample * channelCount;
        }

        public override bool IsPlaying => _isPlaying;

        public override double SecondsElapsed
        {
            get
            {
                lock (_sync)
                {
                    double elapsed = _isPaused ? _pausedAt : _clock.Elapsed.TotalSeconds;
                    return Math.Max(0, elapsed - _pausedTotal);
                }
            }
        }

        public override float Volume
        {
            get => _volume;
            set => _volume = value;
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
                _clock.Restart();
                _pausedTotal = 0;
                _pausedAt = 0;
                _isPaused = false;
                _isPlaying = true;
                PipeReader reader = audioData;
                CancellationToken token = _cts.Token;
                _consumeTask = Task.Run(() => ConsumeLoop(reader, token));
            }
            previous?.Wait(TimeSpan.FromMilliseconds(200));
        }

        public override void Pause()
        {
            lock (_sync)
            {
                if (!_isPlaying || _isPaused) { return; }
                _pausedAt = _clock.Elapsed.TotalSeconds;
                _isPaused = true;
            }
        }

        public override void Resume()
        {
            lock (_sync)
            {
                if (!_isPlaying || !_isPaused) { return; }
                _pausedTotal += _clock.Elapsed.TotalSeconds - _pausedAt;
                _pausedAt = 0;
                _isPaused = false;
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
        }

        private void StopLocked()
        {
            _isPlaying = false;
            _isPaused = false;
            _cts?.Cancel();
            _cts = null;
            _clock.Stop();
        }

        private async Task ConsumeLoop(PipeReader reader, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    ReadResult result = await reader.ReadAsync(token);
                    reader.AdvanceTo(result.Buffer.End);
                    if (result.IsCompleted) { break; }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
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
                consume?.Wait(TimeSpan.FromMilliseconds(200));
            }
            catch (AggregateException)
            {
            }
            return default;
        }
    }
}
