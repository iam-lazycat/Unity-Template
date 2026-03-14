using System.Collections.Generic;
using UnityEngine;

namespace StudioAudio
{
    /// <summary>
    /// ScriptableObject registry for audio assets.
    /// Mirrors the project's pattern of ScriptableObject-based data (like WorldExaminable data, etc.)
    ///
    /// Create: Right-click in Project → Create → StudioAudio → AudioLibrary
    ///
    /// Usage:
    ///   [SerializeField] private AudioLibrary sfxLibrary;
    ///   sfxLibrary.Play("footstep_dirt");
    ///   sfxLibrary.Play("explosion", transform.position);
    /// </summary>
    [CreateAssetMenu(fileName = "AudioLibrary", menuName = "StudioAudio/AudioLibrary")]
    public class AudioLibrary : ScriptableObject
    {
        // ── Data ──────────────────────────────────────────────────────────────

        [System.Serializable]
        public class Entry
        {
            [Tooltip("Unique key used to look up this clip at runtime.")]
            public string    key;
            public AudioClip clip;
            public AudioBus  bus            = AudioBus.SFX;

            [Range(0f, 1f)]
            public float     volume         = 1f;

            [Range(0.5f, 2f)]
            public float     pitch          = 1f;

            [Tooltip("If true, pitch is randomized ± variance on each play.")]
            public bool      randomizePitch = false;

            [Range(0f, 0.3f)]
            public float     pitchVariance  = 0.05f;

            [Tooltip("Optional: 3D spatial settings. Leave null for 2D.")]
            public SpatialConfig spatialConfig;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();

        // ── Runtime cache ─────────────────────────────────────────────────────

        // Dictionary built once on first access — avoids O(n) lookup per call
        private Dictionary<string, Entry> _cache;

        private Dictionary<string, Entry> Cache
        {
            get
            {
                if (_cache == null) RebuildCache();
                return _cache;
            }
        }

        private void OnEnable() => RebuildCache();

        private void RebuildCache()
        {
            _cache = new Dictionary<string, Entry>(entries.Count);
            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.key)) continue;
                if (_cache.ContainsKey(e.key))
                {
#if UNITY_EDITOR
                    Debug.LogWarning($"[AudioLibrary] Duplicate key '{e.key}' in {name}. Keeping first.");
#endif
                    continue;
                }
                _cache[e.key] = e;
            }
        }

        // ── Public API ────────────────────────────────────────────────────────

        public bool TryGet(string key, out Entry entry) => Cache.TryGetValue(key, out entry);

        /// <summary>Play a 2D sound by key.</summary>
        public AudioHandle Play(string key)
        {
            if (!TryGet(key, out Entry e)) return LogMissing(key);
            return AudioManager.Instance.Play(BuildRequest(e));
        }

        /// <summary>Play a 3D sound by key at a world position.</summary>
        public AudioHandle Play(string key, Vector3 worldPosition)
        {
            if (!TryGet(key, out Entry e)) return LogMissing(key);
            return AudioManager.Instance.Play(BuildRequest(e).At(worldPosition, e.spatialConfig));
        }

        /// <summary>Play a 3D sound by key attached to a moving transform.</summary>
        public AudioHandle Play(string key, Transform followTarget)
        {
            if (!TryGet(key, out Entry e)) return LogMissing(key);
            return AudioManager.Instance.Play(BuildRequest(e).AttachedTo(followTarget, e.spatialConfig));
        }

        // ── Private ───────────────────────────────────────────────────────────

        private AudioPlayRequest BuildRequest(Entry e)
        {
            float pitch = e.randomizePitch
                ? e.pitch + Random.Range(-e.pitchVariance, e.pitchVariance)
                : e.pitch;

            return AudioPlayRequest.For(e.clip).OnBus(e.bus).WithVolume(e.volume).WithPitch(pitch);
        }

        private AudioHandle LogMissing(string key)
        {
#if UNITY_EDITOR
            Debug.LogWarning($"[AudioLibrary] Key '{key}' not found in {name}.");
#endif
            return AudioHandle.Invalid;
        }
    }
}
