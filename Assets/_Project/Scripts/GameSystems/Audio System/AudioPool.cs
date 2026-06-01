using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace LazyCat.AudioSystem
{
    /// <summary>
    /// Object pool for AudioSources, one stack per bus.
    ///
    /// Design constraints (matching project style):
    ///   • Zero GetComponent calls in Rent/Return hot paths.
    ///     Bus affinity is stored in a parallel Dictionary keyed by source instance ID,
    ///     not a component tag — avoids any per-frame allocation.
    ///   • Grow-on-demand up to maxSize; warns once when exhausted.
    ///   • Two overflow policies: Discard or StealOldest.
    ///     AudioManager passes its active handle list for steal resolution.
    /// </summary>
    internal sealed class AudioPool
    {
        // ── Config ────────────────────────────────────────────────────────────

        private readonly Transform             _poolRoot;
        private readonly int                   _maxPerBus;
        private readonly PoolOverflowPolicy    _overflow;
        private readonly AudioMixerGroup[]     _groups;        // indexed by (int)AudioBus

        // ── State ─────────────────────────────────────────────────────────────

        // Per-bus free stacks
        private readonly Dictionary<AudioBus, Stack<AudioSource>> _free;

        // Count of all live sources (free + rented) per bus
        private readonly Dictionary<AudioBus, int> _liveCount;

        // Bus affinity map — keyed by AudioSource.GetInstanceID() (int, no alloc)
        // Avoids GetComponent in Return()
        private readonly Dictionary<int, AudioBus> _busOf;

        // ── Constructor ───────────────────────────────────────────────────────

        internal AudioPool(Transform poolRoot, int initialPerBus, int maxPerBus,
                           PoolOverflowPolicy overflow, AudioMixerGroup[] groups)
        {
            _poolRoot  = poolRoot;
            _maxPerBus = maxPerBus;
            _overflow  = overflow;
            _groups    = groups;

            int busCount = System.Enum.GetValues(typeof(AudioBus)).Length;
            _free      = new Dictionary<AudioBus, Stack<AudioSource>>(busCount);
            _liveCount = new Dictionary<AudioBus, int>(busCount);
            _busOf     = new Dictionary<int, AudioBus>(maxPerBus * busCount);

            // Pre-warm
            foreach (AudioBus bus in System.Enum.GetValues(typeof(AudioBus)))
            {
                _free[bus]      = new Stack<AudioSource>(initialPerBus);
                _liveCount[bus] = 0;

                for (int i = 0; i < initialPerBus; i++)
                    _free[bus].Push(CreateSource(bus));
            }
        }

        // ══════════════════════════ Public API ════════════════════════════════

        /// <summary>
        /// Rent a source configured for the given bus.
        /// Returns null only when pool is exhausted AND overflow = Discard.
        /// activeHandles is used by StealOldest — pass AudioManager's live list.
        /// </summary>
        internal AudioSource Rent(AudioBus bus, List<AudioHandle> activeHandles)
        {
            // Fast path: free source available
            if (_free[bus].Count > 0)
                return ActivateSource(_free[bus].Pop(), bus);

            // Grow if under limit
            if (_liveCount[bus] < _maxPerBus)
                return ActivateSource(CreateSource(bus), bus);

            // Exhausted
#if UNITY_EDITOR
            Debug.LogWarning($"[AudioPool] Bus '{bus}' pool exhausted (max {_maxPerBus}). " +
                             $"Policy: {_overflow}. Consider raising maxPoolSize.");
#endif

            if (_overflow == PoolOverflowPolicy.StealOldest)
                return StealOldest(bus, activeHandles);

            return null; // Discard
        }

        /// <summary>Return a source to the pool. Safe to call with null.</summary>
        internal void Return(AudioSource src)
        {
            if (src == null) return;

            src.Stop();
            src.clip   = null;
            src.loop   = false;
            src.volume = 1f;
            src.pitch  = 1f;
            src.spatialBlend = 0f;
            src.transform.SetParent(_poolRoot);
            src.transform.localPosition = Vector3.zero;
            src.transform.localRotation = Quaternion.identity;
            src.gameObject.SetActive(false);

            // Bus lookup: O(1) dictionary, zero GetComponent
            if (_busOf.TryGetValue(src.GetInstanceID(), out AudioBus bus))
                _free[bus].Push(src);
            // If not found (shouldn't happen) just discard — avoids wrong-bus returns
        }

        // ══════════════════════════ Internal ═════════════════════════════════

        private AudioSource CreateSource(AudioBus bus)
        {
            var go  = new GameObject($"[Pool] {bus}_{_liveCount[bus]:D3}");
            go.transform.SetParent(_poolRoot);
            go.SetActive(false);

            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;

            int busIdx = (int)bus;
            if (_groups != null && busIdx < _groups.Length)
                src.outputAudioMixerGroup = _groups[busIdx];

            _busOf[src.GetInstanceID()] = bus;
            _liveCount[bus]++;
            return src;
        }

        private AudioSource ActivateSource(AudioSource src, AudioBus bus)
        {
            // Re-apply mixer group in case it was cleared
            int busIdx = (int)bus;
            if (_groups != null && busIdx < _groups.Length)
                src.outputAudioMixerGroup = _groups[busIdx];

            src.spatialBlend = 0f;
            src.loop         = false;
            src.volume       = 1f;
            src.pitch        = 1f;
            src.gameObject.SetActive(true);
            return src;
        }

        private AudioSource StealOldest(AudioBus bus, List<AudioHandle> activeHandles)
        {
            // Find the oldest handle on this bus that is not looping
            for (int i = 0; i < activeHandles.Count; i++)
            {
                var h = activeHandles[i];
                if (h.IsLooping || h.Source == null) continue;
                if (!_busOf.TryGetValue(h.Source.GetInstanceID(), out AudioBus hBus)) continue;
                if (hBus != bus) continue;

                // Force-complete and reclaim
                h.ForceStop();
                AudioSource stolen = h.Source;
                activeHandles.RemoveAt(i);
                return ActivateSource(stolen, bus);
            }

            // All handles on this bus are looping — steal the first looping one
            for (int i = 0; i < activeHandles.Count; i++)
            {
                var h = activeHandles[i];
                if (h.Source == null) continue;
                if (!_busOf.TryGetValue(h.Source.GetInstanceID(), out AudioBus hBus)) continue;
                if (hBus != bus) continue;

                h.ForceStop();
                AudioSource stolen = h.Source;
                activeHandles.RemoveAt(i);
                return ActivateSource(stolen, bus);
            }

            return null;
        }
    }
}
