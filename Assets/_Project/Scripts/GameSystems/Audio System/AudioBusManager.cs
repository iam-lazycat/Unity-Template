using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace LazyCat.AudioSystem
{
    /// <summary>
    /// Owns all AudioMixer group references and exposes volume, mute, and snapshot control.
    ///
    /// Deliberately has zero knowledge of AudioPool or AudioHandle — it only talks to
    /// the AudioMixer asset. AudioManager is the only class that holds both.
    ///
    /// Mixer group names must match AudioBus enum names exactly.
    /// Exposed volume parameters must be named: MasterVolume, MusicVolume, etc.
    /// </summary>
    internal sealed class AudioBusManager
    {
        // ── Mixer parameter name convention ───────────────────────────────────

        // VolumeParam[bus] = name of the exposed float in the AudioMixer
        private static string VolumeParam(AudioBus bus) => $"{bus}Volume";

        // ── State ─────────────────────────────────────────────────────────────

        private readonly AudioMixer          _mixer;
        private readonly AudioMixerGroup[]   _groups;        // indexed by (int)AudioBus
        private readonly float[]             _volumes;       // normalized 0–1, indexed by (int)AudioBus
        private readonly bool[]              _muted;

        // Volume before mute — so unmute restores correctly
        private readonly float[]             _premuteVolumes;

        // ── Constructor ───────────────────────────────────────────────────────

        internal AudioBusManager(AudioMixer mixer)
        {
            _mixer = mixer;

            int count       = System.Enum.GetValues(typeof(AudioBus)).Length;
            _groups         = new AudioMixerGroup[count];
            _volumes        = new float[count];
            _muted          = new bool[count];
            _premuteVolumes = new float[count];

            for (int i = 0; i < count; i++)
            {
                _volumes[i]        = 1f;
                _premuteVolumes[i] = 1f;

                if (mixer == null) continue;

                AudioBus bus = (AudioBus)i;
                AudioMixerGroup[] found = mixer.FindMatchingGroups(bus.ToString());

                if (found != null && found.Length > 0)
                    _groups[i] = found[0];
#if UNITY_EDITOR
                else
                    Debug.LogWarning($"[AudioBusManager] Mixer group '{bus}' not found. " +
                                     $"Ensure the group name matches the AudioBus enum exactly.");
#endif
            }
        }

        // ══════════════════════════ Internal API (for AudioPool) ══════════════

        /// <summary>Returns the AudioMixerGroup for a bus, or null if mixer not assigned.</summary>
        internal AudioMixerGroup GetGroup(AudioBus bus) => _groups[(int)bus];

        /// <summary>Returns all groups as an array indexed by (int)AudioBus, for pool construction.</summary>
        internal AudioMixerGroup[] GetAllGroups() => _groups;

        // ══════════════════════════ Public API ════════════════════════════════

        /// <summary>Set volume for a bus. normalizedVolume is 0–1 linear.</summary>
        public void SetVolume(AudioBus bus, float normalizedVolume)
        {
            if (_muted[(int)bus])
            {
                // Store for post-unmute restore but don't apply to mixer
                _premuteVolumes[(int)bus] = Mathf.Clamp01(normalizedVolume);
                return;
            }

            ApplyVolume(bus, normalizedVolume);
        }

        public float GetVolume(AudioBus bus) => _volumes[(int)bus];

        public void SetMasterVolume(float normalizedVolume) => SetVolume(AudioBus.Master, normalizedVolume);

        public void Mute(AudioBus bus)
        {
            if (_muted[(int)bus]) return;
            _premuteVolumes[(int)bus] = _volumes[(int)bus];
            _muted[(int)bus]          = true;
            ApplyVolume(bus, 0f);
        }

        public void Unmute(AudioBus bus)
        {
            if (!_muted[(int)bus]) return;
            _muted[(int)bus] = false;
            ApplyVolume(bus, _premuteVolumes[(int)bus]);
        }

        public void SetMute(AudioBus bus, bool mute)
        {
            if (mute) Mute(bus); else Unmute(bus);
        }

        public bool IsMuted(AudioBus bus) => _muted[(int)bus];

        /// <summary>Transition to a named AudioMixer snapshot over duration seconds.</summary>
        public void TransitionToSnapshot(string snapshotName, float duration)
        {
            if (_mixer == null) return;

            AudioMixerSnapshot snap = _mixer.FindSnapshot(snapshotName);
            if (snap != null)
                snap.TransitionTo(duration);
#if UNITY_EDITOR
            else
                Debug.LogWarning($"[AudioBusManager] Snapshot '{snapshotName}' not found.");
#endif
        }

        // ── Utilities ─────────────────────────────────────────────────────────

        /// <summary>Convert linear 0–1 to dB. Clamps to -80 dB at silence.</summary>
        public static float LinearToDecibel(float linear)
            => linear > 0.0001f ? Mathf.Log10(linear) * 20f : -80f;

        public static float DecibelToLinear(float db) => Mathf.Pow(10f, db / 20f);

        // ── Private ───────────────────────────────────────────────────────────

        private void ApplyVolume(AudioBus bus, float normalized)
        {
            normalized          = Mathf.Clamp01(normalized);
            _volumes[(int)bus]  = normalized;

            if (_mixer != null)
                _mixer.SetFloat(VolumeParam(bus), LinearToDecibel(normalized));
        }
    }
}
