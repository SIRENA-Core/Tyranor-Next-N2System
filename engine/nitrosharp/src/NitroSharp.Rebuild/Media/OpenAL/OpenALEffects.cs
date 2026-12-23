using System;
using OpenAL;

namespace NitroSharp.Media.OpenAL
{
    /// <summary>The effects extension (ALC_EXT_EFX), which the bundled wrapper does not declare.</summary>
    internal sealed unsafe class OpenALEffects
    {
        private const int EffectType = 0x8001, FilterType = 0x8001;
        private const int EffectReverb = 1, EffectChorus = 2, EffectEcho = 4;
        private const int SlotEffect = 1, SlotGain = 2;
        private const int FilterLowpass = 1, LowpassGain = 1, LowpassGainHF = 2;
        private const int SourceDirectFilter = 0x20005, SourceAuxiliarySend = 0x20006;

        private readonly delegate* unmanaged[Cdecl]<int, uint*, void> _genEffects, _genSlots, _genFilters;
        private readonly delegate* unmanaged[Cdecl]<int, uint*, void> _deleteEffects, _deleteSlots, _deleteFilters;
        private readonly delegate* unmanaged[Cdecl]<uint, int, int, void> _effecti, _sloti, _filteri;
        private readonly delegate* unmanaged[Cdecl]<uint, int, float, void> _effectf, _slotf, _filterf;

        private OpenALEffects()
        {
            _genEffects = (delegate* unmanaged[Cdecl]<int, uint*, void>)Load("alGenEffects");
            _deleteEffects = (delegate* unmanaged[Cdecl]<int, uint*, void>)Load("alDeleteEffects");
            _effecti = (delegate* unmanaged[Cdecl]<uint, int, int, void>)Load("alEffecti");
            _effectf = (delegate* unmanaged[Cdecl]<uint, int, float, void>)Load("alEffectf");
            _genSlots = (delegate* unmanaged[Cdecl]<int, uint*, void>)Load("alGenAuxiliaryEffectSlots");
            _deleteSlots = (delegate* unmanaged[Cdecl]<int, uint*, void>)Load("alDeleteAuxiliaryEffectSlots");
            _sloti = (delegate* unmanaged[Cdecl]<uint, int, int, void>)Load("alAuxiliaryEffectSloti");
            _slotf = (delegate* unmanaged[Cdecl]<uint, int, float, void>)Load("alAuxiliaryEffectSlotf");
            _genFilters = (delegate* unmanaged[Cdecl]<int, uint*, void>)Load("alGenFilters");
            _deleteFilters = (delegate* unmanaged[Cdecl]<int, uint*, void>)Load("alDeleteFilters");
            _filteri = (delegate* unmanaged[Cdecl]<uint, int, int, void>)Load("alFilteri");
            _filterf = (delegate* unmanaged[Cdecl]<uint, int, float, void>)Load("alFilterf");
        }

        /// <summary>Null when the device has no effects; sounds then stay dry.</summary>
        public static OpenALEffects? TryLoad(IntPtr device)
        {
            try
            {
                return ALC11.alcIsExtensionPresent(device, "ALC_EXT_EFX") ? new OpenALEffects() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static IntPtr Load(string name)
        {
            IntPtr proc = AL10.alGetProcAddress(name);
            return proc != IntPtr.Zero ? proc : throw new EntryPointNotFoundException(name);
        }

        /// <summary>An effect slot that applies <paramref name="effect"/>, 0 when there is none left.</summary>
        public uint CreateSlot(AudioEffect effect)
        {
            AL10.alGetError();
            uint slot = 0, handle = 0;
            _genSlots(1, &slot);
            if (AL10.alGetError() != AL10.AL_NO_ERROR) { return 0; }
            _genEffects(1, &handle);
            if (AL10.alGetError() == AL10.AL_NO_ERROR)
            {
                Configure(handle, effect);
                _sloti(slot, SlotEffect, (int)handle);
                _slotf(slot, SlotGain, effect.WetGain);
                bool applied = AL10.alGetError() == AL10.AL_NO_ERROR;
                // The slot keeps its own copy of the parameters.
                _deleteEffects(1, &handle);
                if (applied) { return slot; }
            }
            DeleteSlot(slot);
            return 0;
        }

        public void DeleteSlot(uint slot) => _deleteSlots(1, &slot);

        public void Attach(uint source, uint slot, float dryGain)
        {
            AL10.alSource3i(source, SourceAuxiliarySend, (int)slot, 0, 0);
            if (dryGain >= 1.0f)
            {
                AL10.alSourcei(source, SourceDirectFilter, 0);
                return;
            }
            uint filter = 0;
            _genFilters(1, &filter);
            _filteri(filter, FilterType, FilterLowpass);
            _filterf(filter, LowpassGain, dryGain);
            _filterf(filter, LowpassGainHF, 1.0f);
            // The source copies the filter, too.
            AL10.alSourcei(source, SourceDirectFilter, (int)filter);
            _deleteFilters(1, &filter);
        }

        private void Configure(uint handle, AudioEffect effect)
        {
            switch (effect.Kind)
            {
                case AudioEffectKind.Reverb:
                    ReverbPreset room = effect.Room;
                    _effecti(handle, EffectType, EffectReverb);
                    _effectf(handle, 0x1, room.Density / 100.0f);
                    _effectf(handle, 0x2, room.Diffusion / 100.0f);
                    _effectf(handle, 0x3, Gain(room.Room, 1.0f));
                    _effectf(handle, 0x4, Gain(room.RoomHF, 1.0f));
                    _effectf(handle, 0x5, room.DecayTime);
                    _effectf(handle, 0x6, room.DecayHFRatio);
                    _effectf(handle, 0x7, Gain(room.Reflections, 3.16f));
                    _effectf(handle, 0x8, room.ReflectionsDelay);
                    _effectf(handle, 0x9, Gain(room.Reverb, 10.0f));
                    _effectf(handle, 0xA, room.ReverbDelay);
                    break;
                case AudioEffectKind.Chorus:
                    _effecti(handle, EffectType, EffectChorus);
                    // What SoundEffect cannot set stays at the DirectSound default:
                    // a sine of 1.1 Hz, the sides 90 degrees apart.
                    _effecti(handle, 0x1, 0);
                    _effecti(handle, 0x2, 90);
                    _effectf(handle, 0x3, 1.1f);
                    _effectf(handle, 0x4, effect.Depth / 100.0f);
                    _effectf(handle, 0x5, effect.Feedback / 100.0f);
                    _effectf(handle, 0x6, Math.Min(effect.Delay / 1000.0f, 0.016f));
                    break;
                case AudioEffectKind.Echo:
                    (float delay, float offset) = EchoDelays(effect.Delay, effect.RightDelay);
                    _effecti(handle, EffectType, EffectEcho);
                    _effectf(handle, 0x1, delay);
                    _effectf(handle, 0x2, offset);
                    _effectf(handle, 0x3, 0.0f);
                    _effectf(handle, 0x4, Math.Min(effect.Feedback / 100.0f, 0.99f));
                    _effectf(handle, 0x5, Math.Sign(effect.RightDelay - effect.Delay));
                    break;
            }
        }

        /// <summary>
        /// Time of the first tap and from it to the second, in seconds. OpenAL allows 207 ms
        /// and 404 ms, so a longer DirectSound delay is cut short.
        /// </summary>
        internal static (float Delay, float Offset) EchoDelays(int left, int right)
            => (Math.Min(Math.Min(left, right) / 1000.0f, 0.207f),
                Math.Min(Math.Abs(right - left) / 1000.0f, 0.404f));

        internal static float Gain(int millibels, float max)
            => Math.Min(MathF.Pow(10.0f, millibels / 2000.0f), max);
    }
}
