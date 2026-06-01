using System.Collections.Generic;
using UnityEngine;

namespace LazyCat.AudioSystem
{
    [CreateAssetMenu(fileName = "AudioLibrary", menuName = "StudioAudio/AudioLibrary")]
    public class AudioLibrary : ScriptableObject
    {
        // ───────────────── CATEGORY ─────────────────

        [System.Serializable]
        public class Category
        {
            public string prefix; // "footstep", "player", "env"
            public List<Entry> entries = new List<Entry>();
        }

        // ───────────────── ENTRY ─────────────────

        [System.Serializable]
        public class Entry
        {
            public string key;
            public AudioClip clip;
            public AudioBus bus = AudioBus.SFX;

            [Range(0f, 1f)] public float volume = 1f;
            [Range(0.5f, 2f)] public float pitch = 1f;
            public float fadeIn = 0f;
            public float fadeOut = 0.2f;
            public bool loop = false;

            public bool randomizePitch = false;
            [Range(0f, 0.3f)] public float pitchVariance = 0.05f;

            public SpatialConfig spatialConfig;
        }

        // ───────────────── DATA ─────────────────

        [SerializeField] private List<Category> categories = new();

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

        // ───────────────── CACHE BUILD ─────────────────

        private void RebuildCache()
        {
            _cache = new Dictionary<string, Entry>();

            foreach (var category in categories)
            {
                foreach (var e in category.entries)
                {
                    if (string.IsNullOrEmpty(e.key)) continue;

                    string finalKey = e.key;

                    if (_cache.ContainsKey(finalKey))
                    {
#if UNITY_EDITOR
                        Debug.LogWarning($"[AudioLibrary] Duplicate key '{finalKey}' in {name}");
#endif
                        continue;
                    }

                    _cache[finalKey] = e;
                }
            }
        }

        // ───────────────── API ─────────────────

        public bool TryGet(string key, out Entry entry)
            => Cache.TryGetValue(key, out entry);

        public AudioHandle Play(string key)
        {
            if (!TryGet(key, out var e)) return LogMissing(key);
            return AudioManager.Instance.Play(BuildRequest(e));
        }

        public AudioHandle Play(string key, Vector3 pos)
        {
            if (!TryGet(key, out var e)) return LogMissing(key);
            return AudioManager.Instance.Play(BuildRequest(e).At(pos, e.spatialConfig));
        }

        public AudioHandle Play(string key, Transform target)
        {
            if (!TryGet(key, out var e)) return LogMissing(key);

            var handle = AudioManager.Instance.Play(
                BuildRequest(e).AttachedTo(target, e.spatialConfig)
            );

            if (handle.IsValid)
            {
                handle.IsLooping = e.loop;

                if (e.fadeIn > 0f)
                {
                    handle.SetVolume(0f);
                    handle.FadeTo(e.volume, e.fadeIn);
                }
            }

            return handle;
        }

        // ───────────────── BUILD ─────────────────

        private AudioPlayRequest BuildRequest(Entry e)
        {
            float pitch = e.randomizePitch
                ? e.pitch + Random.Range(-e.pitchVariance, e.pitchVariance)
                : e.pitch;

            return AudioPlayRequest
                .For(e.clip)
                .OnBus(e.bus)
                .WithVolume(e.volume)
                .WithPitch(pitch);
        }

        private AudioHandle LogMissing(string key)
        {
#if UNITY_EDITOR
            Debug.LogWarning($"[AudioLibrary] Key '{key}' not found in {name}");
#endif
            return AudioHandle.Invalid;
        }

        // ───────────────── HELPER ─────────────────
        public void Stop(string key, AudioHandle handle)
        {
            if (handle == null || !handle.IsValid) return;

            if (!TryGet(key, out var e))
            {
                handle.FadeOutAndStop(0.2f);
                return;
            }

            handle.FadeOutAndStop(e.fadeOut);
        }

    }
}