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

        private OpenALAudioDevice(in AudioParameters audioParameters, IntPtr device, IntPtr context)
            : base(in audioParameters)
        {
            DeviceHandle = device;
            _context = context;
        }

        public IntPtr DeviceHandle { get; }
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
                var result = new OpenALAudioDevice(in audioParameters, device, context);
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
            IntPtr name = ALC10.alcGetString(DeviceHandle, ALC10.ALC_DEVICE_SPECIFIER);
            return System.Runtime.InteropServices.Marshal.PtrToStringAnsi(name) ?? "unknown";
        }

        public override AudioSource CreateAudioSource(int bufferSize = 16 * 1024, int bufferCount = 16)
        {
            var source = new OpenALAudioSource(this, bufferSize, bufferCount);
            _sources.Add(source);
            return source;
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

            ALC10.alcMakeContextCurrent(IntPtr.Zero);
            ALC10.alcDestroyContext(_context);
            ALC10.alcCloseDevice(DeviceHandle);
        }
    }
}
