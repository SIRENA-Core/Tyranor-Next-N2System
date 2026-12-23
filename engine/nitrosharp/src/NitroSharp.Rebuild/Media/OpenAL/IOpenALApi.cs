using System;
using OpenAL;

namespace NitroSharp.Media.OpenAL
{
    /// <summary>
    /// The subset of OpenAL the engine uses. Everything goes through this
    /// interface so the streaming logic can be tested without a device.
    /// </summary>
    internal interface IOpenALApi
    {
        bool IsAvailable { get; }

        uint CreateSource();
        void DeleteSource(uint source);

        uint CreateBuffer();
        void DeleteBuffer(uint buffer);

        void BufferData(uint buffer, byte[] data, int format, int sampleRate);
        void QueueBuffer(uint source, uint buffer);
        uint UnqueueBuffer(uint source);
        void SetLooping(uint source, bool looping);
        void SetGain(uint source, float gain);
        void SetPitch(uint source, float pitch);
        void SetPosition(uint source, float x, float y, float z);

        /// <summary>Returns an effect slot, or 0 when effects are unsupported or used up.</summary>
        uint CreateEffectSlot(AudioEffect effect);
        void DeleteEffectSlot(uint slot);
        /// <summary>Sends the source through the slot; slot 0 with gain 1 is a plain source.</summary>
        void SetEffectSlot(uint source, uint slot, float dryGain);

        void Play(uint source);
        void Pause(uint source);
        void Stop(uint source);

        int GetState(uint source);
        int GetProcessedBuffers(uint source);
        int GetQueuedBuffers(uint source);
        int GetSampleOffset(uint source);

        /// <summary>Device-wide pause; returns false when unsupported.</summary>
        bool PauseDevice();
        bool ResumeDevice();
    }

    internal enum OpenALSourceState
    {
        Initial = 0x1011,
        Playing = 0x1012,
        Paused = 0x1013,
        Stopped = 0x1014
    }

    internal enum OpenALFormat
    {
        Mono16 = 0x1101,
        Stereo16 = 0x1103
    }

    /// <summary>
    /// Real OpenAL Soft binding. Only touched on the audio thread(s) that own
    /// the sources, plus the engine thread for device pause.
    /// </summary>
    internal sealed class OpenALApi : IOpenALApi
    {
        private readonly IntPtr _device;
        private delegate bool DevicePauseProc(IntPtr device);
        private readonly DevicePauseProc? _devicePause;
        private readonly DevicePauseProc? _deviceResume;
        private readonly OpenALEffects? _effects;

        public OpenALApi(IntPtr device)
        {
            _device = device;
            _devicePause = LoadDeviceProc("alcDevicePauseSOFT");
            _deviceResume = LoadDeviceProc("alcDeviceResumeSOFT");
            _effects = OpenALEffects.TryLoad(device);
        }

        public bool IsAvailable => _device != IntPtr.Zero;

        private DevicePauseProc? LoadDeviceProc(string name)
        {
            try
            {
                IntPtr proc = ALC10.alcGetProcAddress(_device, name);
                return proc == IntPtr.Zero
                    ? null
                    : System.Runtime.InteropServices.Marshal
                        .GetDelegateForFunctionPointer<DevicePauseProc>(proc);
            }
            catch
            {
                return null;
            }
        }

        public uint CreateSource()
        {
            AL10.alGenSources(1, out uint source);
            return source;
        }

        public void DeleteSource(uint source) => AL10.alDeleteSources(1, ref source);

        public uint CreateBuffer()
        {
            AL10.alGenBuffers(1, out uint buffer);
            return buffer;
        }

        public void DeleteBuffer(uint buffer) => AL10.alDeleteBuffers(1, ref buffer);

        public void BufferData(uint buffer, byte[] data, int format, int sampleRate)
            => AL10.alBufferData(buffer, format, data, data.Length, sampleRate);

        public void QueueBuffer(uint source, uint buffer)
            => AL10.alSourceQueueBuffers(source, 1, [buffer]);

        public uint UnqueueBuffer(uint source)
        {
            uint buffer = 0;
            AL10.alSourceUnqueueBuffers(source, 1, ref buffer);
            return buffer;
        }

        public void SetLooping(uint source, bool looping)
            => AL10.alSourcei(source, AL10.AL_LOOPING, looping ? 1 : 0);

        public void SetGain(uint source, float gain) => AL10.alSourcef(source, AL10.AL_GAIN, gain);

        public void SetPitch(uint source, float pitch) => AL10.alSourcef(source, AL10.AL_PITCH, pitch);

        public void SetPosition(uint source, float x, float y, float z)
            => AL10.alSource3f(source, AL10.AL_POSITION, x, y, z);

        public uint CreateEffectSlot(AudioEffect effect) => _effects?.CreateSlot(effect) ?? 0;
        public void DeleteEffectSlot(uint slot) => _effects?.DeleteSlot(slot);

        public void SetEffectSlot(uint source, uint slot, float dryGain)
            => _effects?.Attach(source, slot, dryGain);

        public void Play(uint source) => AL10.alSourcePlay(source);
        public void Pause(uint source) => AL10.alSourcePause(source);
        public void Stop(uint source) => AL10.alSourceStop(source);

        public int GetState(uint source)
        {
            AL10.alGetSourcei(source, AL10.AL_SOURCE_STATE, out int state);
            return state;
        }

        public int GetProcessedBuffers(uint source)
        {
            AL10.alGetSourcei(source, AL10.AL_BUFFERS_PROCESSED, out int processed);
            return processed;
        }

        public int GetQueuedBuffers(uint source)
        {
            AL10.alGetSourcei(source, AL10.AL_BUFFERS_QUEUED, out int queued);
            return queued;
        }

        public int GetSampleOffset(uint source)
        {
            // AL_SAMPLE_OFFSET is not declared by the bundled wrapper.
            const int AlSampleOffset = 0x1025;
            AL10.alGetSourcei(source, AlSampleOffset, out int offset);
            return offset;
        }

        public bool PauseDevice() => _devicePause is not null && _devicePause(_device);
        public bool ResumeDevice() => _deviceResume is not null && _deviceResume(_device);
    }
}
