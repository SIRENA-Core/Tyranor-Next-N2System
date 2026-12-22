using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OpenAL;
using ZeroLog;

namespace NitroSharp.Media.OpenAL
{
    internal sealed class OpenALAudioDevice : AudioDevice
    {
        private readonly List<OpenALAudioSource> _sources = [];
        private readonly IntPtr _context;
        private readonly Log? _log;
        private readonly List<OpenALAudioSource> _suspendedSources = [];
        private bool _suspended;

        private OpenALAudioDevice(
            in AudioParameters audioParameters,
            IntPtr device,
            IntPtr context,
            IOpenALApi api,
            Log? log)
            : base(in audioParameters)
        {
            DeviceHandle = device;
            _context = context;
            Api = api;
            _log = log;
        }

        /// <summary>
        /// Builds a device around an injected API. Used by tests, and by the
        /// real path through <see cref="TryCreate"/>.
        /// </summary>
        internal OpenALAudioDevice(in AudioParameters audioParameters, IOpenALApi api, Log? log)
            : this(in audioParameters, IntPtr.Zero, IntPtr.Zero, api, log)
        {
        }

        public IntPtr DeviceHandle { get; }
        public IOpenALApi Api { get; }
        public override AudioBackend Backend => AudioBackend.OpenAL;

        /// <summary>
        /// Opens the OpenAL Soft device. Returns null when the platform library
        /// cannot be loaded or no playback device is usable, so the caller can
        /// fall back to the null backend instead of failing startup.
        /// </summary>
        public static OpenALAudioDevice? TryCreate(in AudioParameters audioParameters, Log? log)
        {
            IntPtr device = IntPtr.Zero;
            IntPtr context = IntPtr.Zero;
            try
            {
                device = ALC10.alcOpenDevice(null);
                if (device == IntPtr.Zero)
                {
                    log?.Warn($"OpenAL: alcOpenDevice failed (0x{ALC10.alcGetError(IntPtr.Zero):X8}).");
                    return null;
                }

                context = ALC10.alcCreateContext(device, null);
                if (context == IntPtr.Zero || !ALC10.alcMakeContextCurrent(context))
                {
                    log?.Warn($"OpenAL: alcCreateContext failed (0x{ALC10.alcGetError(device):X8}).");
                    if (context != IntPtr.Zero) { ALC10.alcDestroyContext(context); }
                    ALC10.alcCloseDevice(device);
                    return null;
                }

                AL10.alGetError();
                var api = new OpenALApi(device);
                var result = new OpenALAudioDevice(in audioParameters, device, context, api, log);
                log?.Info($"OpenAL: device '{result.GetDeviceName()}' ready, {audioParameters.SampleRate} Hz.");
                return result;
            }
            catch (Exception e)
            {
                log?.Warn($"OpenAL: backend unavailable ({e.GetBaseException().Message}).");
                if (context != IntPtr.Zero) { ALC10.alcDestroyContext(context); }
                if (device != IntPtr.Zero) { ALC10.alcCloseDevice(device); }
                return null;
            }
        }

        private string GetDeviceName()
        {
            if (DeviceHandle == IntPtr.Zero) { return "injected"; }
            IntPtr name = ALC10.alcGetString(DeviceHandle, ALC10.ALC_DEVICE_SPECIFIER);
            return System.Runtime.InteropServices.Marshal.PtrToStringAnsi(name) ?? "unknown";
        }

        public override AudioSource CreateAudioSource(int bufferSize = 16 * 1024, int bufferCount = 16)
        {
            var source = new OpenALAudioSource(
                Api,
                (int)AudioParameters.SampleRate,
                AudioParameters.ChannelCount,
                bufferSize,
                bufferCount);
            _sources.Add(source);
            return source;
        }

        /// <summary>
        /// Stops output when the app goes to the background. Uses the device-wide
        /// alcDevicePauseSOFT when available, otherwise pauses each playing
        /// source. Only sources that were playing are resumed later.
        /// </summary>
        public override void Suspend()
        {
            if (_suspended) { return; }
            _suspended = true;

            if (Api.PauseDevice())
            {
                _log?.Info("OpenAL: device paused (background).");
                return;
            }

            _suspendedSources.Clear();
            foreach (OpenALAudioSource source in _sources)
            {
                if (source.SuspendForDevice()) { _suspendedSources.Add(source); }
            }
            _log?.Info("OpenAL: sources paused (background, no device pause extension).");
        }

        public override void Resume()
        {
            if (!_suspended) { return; }
            _suspended = false;

            if (Api.ResumeDevice())
            {
                return;
            }

            foreach (OpenALAudioSource source in _suspendedSources)
            {
                source.ResumeFromDevice(wasPlaying: true);
            }
            _suspendedSources.Clear();
        }

        public override async ValueTask DisposeAsync()
        {
            // Sources stop and release their OpenAL objects first; the context
            // must stay current until every source is deleted.
            foreach (OpenALAudioSource source in _sources)
            {
                await source.DisposeAsync();
            }
            _sources.Clear();

            if (_context != IntPtr.Zero)
            {
                ALC10.alcMakeContextCurrent(IntPtr.Zero);
                ALC10.alcDestroyContext(_context);
            }
            if (DeviceHandle != IntPtr.Zero)
            {
                ALC10.alcCloseDevice(DeviceHandle);
            }
        }
    }
}
