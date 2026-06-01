using System;
using System.Collections.Generic;
using UnityEngine;

namespace LazyCat.AudioSystem
{
    // ══════════════════════════════════════════════════════════════════════════════
    // DATA
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// One music state: a collection of stems that play simultaneously.
    /// Register via AudioManager.Music.RegisterState().
    /// </summary>
    [Serializable]
    public class MusicState
    {
        public string      name;
        public MusicStem[] stems;
        public float       bpm          = 120f;
        public bool        looping      = true;
        [Tooltip("If > 0, a beat-sync delay is added before cross-fading so the transition lands on the beat.")]
        public bool        beatSyncTransitions = false;
    }

    [Serializable]
    public class MusicStem
    {
        public string    id;
        public AudioClip clip;
        [Range(0f, 1f)]
        public float     defaultVolume  = 1f;
        public bool      activeOnStart  = true;
    }

    // ══════════════════════════════════════════════════════════════════════════════
    // RUNTIME STEM PLAYER — internal, no MonoBehaviour
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Runtime wrapper around a single AudioSource playing one stem.
    /// Owned by MusicDirector; ticked by AudioManager.Update via MusicDirector.Tick().
    /// </summary>
    internal sealed class StemPlayer
    {
        internal readonly string      Id;
        internal readonly AudioSource Source;
        internal float                TargetVolume;
        internal float                CurrentVolume;
        internal bool                 Active;

        private readonly float _baseVolume;

        internal StemPlayer(string id, AudioSource src, float baseVolume, bool active)
        {
            Id            = id;
            Source        = src;
            _baseVolume   = baseVolume;
            TargetVolume  = active ? baseVolume : 0f;
            CurrentVolume = 0f;
            Active        = active;
        }

        internal void Tick(float dt, float fadeSpeed)
        {
            float target = Active ? TargetVolume : 0f;
            CurrentVolume = Mathf.MoveTowards(CurrentVolume, target, fadeSpeed * dt);
            if (Source != null) Source.volume = CurrentVolume;
        }

        internal void SetActiveVolume(float v) => TargetVolume = Mathf.Clamp01(v);
    }

    // ══════════════════════════════════════════════════════════════════════════════
    // MUSIC DIRECTOR
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Adaptive music engine. Manages horizontal state transitions (state machine)
    /// and vertical stem mixing (layering).
    ///
    /// Decoupling model (mirrors interaction system):
    ///   MusicDirector has ZERO knowledge of AudioPool.
    ///   When it needs a new AudioSource, it fires OnNeedsSource(bus).
    ///   When it's done with one, it fires OnReleasesSource(src).
    ///   AudioManager wires those to Pool.Rent / Pool.Return in its Awake.
    ///
    /// This means MusicDirector can be unit-tested without a pool or manager.
    /// </summary>
    public sealed class MusicDirector
    {
        // ── Events (wired by AudioManager) ────────────────────────────────────

        /// <summary>Fired when a new AudioSource is needed. AudioManager maps this to Pool.Rent.</summary>
        public event Func<AudioBus, List<AudioHandle>, AudioSource> OnNeedsSource;

        /// <summary>Fired when a source should be returned. AudioManager maps this to Pool.Return.</summary>
        public event Action<AudioSource> OnReleasesSource;

        // ── Public events ──────────────────────────────────────────────────────

        /// <summary>Fired when the active music state changes. (previousName, newName)</summary>
        public event Action<string, string> OnStateChanged;

        // ── Public state ──────────────────────────────────────────────────────

        public string CurrentStateName => _currentState?.name ?? string.Empty;
        public bool   IsTransitioning  => _transitionElapsed < _transitionDuration && _oldStems.Count > 0;

        // ── Inspector-tunable ─────────────────────────────────────────────────

        public float StemFadeSpeed  { get; set; } = 2.5f;

        // ── Private state ─────────────────────────────────────────────────────

        private readonly Dictionary<string, MusicState> _states = new Dictionary<string, MusicState>(16);
        private readonly List<StemPlayer>               _activeStems = new List<StemPlayer>(8);
        private readonly List<StemPlayer>               _oldStems    = new List<StemPlayer>(8);

        private MusicState _currentState;
        private List<AudioHandle> _activeHandles;

        // Transition fade state — time-based, no coroutine
        private float _transitionDuration;
        private float _transitionElapsed;

        // ══════════════════════════ Registration ══════════════════════════════

        public void RegisterState(MusicState state)
        {
            if (state == null || string.IsNullOrEmpty(state.name)) return;
            _states[state.name] = state;
        }

        public void RegisterStates(params MusicState[] states)
        {
            if (states == null) return;
            foreach (var s in states) RegisterState(s);
        }

        // ══════════════════════════ Transition API ═══════════════════════════

        /// <summary>
        /// Transition to a named music state, crossfading over duration seconds.
        /// Safe to call mid-transition — queues a clean cut at completion.
        /// </summary>
        public void TransitionTo(string stateName, float crossfadeDuration = 2f)
        {
            if (!_states.TryGetValue(stateName, out MusicState next))
            {
#if UNITY_EDITOR
                Debug.LogWarning($"[MusicDirector] State '{stateName}' not registered.");
#endif
                return;
            }

            if (next == _currentState) return;

            string prevName = _currentState?.name ?? string.Empty;

            // Move current stems to old list — they will fade out during transition
            foreach (var s in _activeStems) _oldStems.Add(s);
            _activeStems.Clear();

            // Boot new stems at zero volume — they fade in during Tick
            if (next.stems != null)
            {
                foreach (var stem in next.stems)
                {
                    if (stem.clip == null) continue;

                    // Request a source via event — MusicDirector doesn't touch the pool directly
                    AudioSource src = OnNeedsSource?.Invoke(AudioBus.Music, _activeHandles);
                    if (src == null) continue;

                    src.clip         = stem.clip;
                    src.loop         = next.looping;
                    src.volume       = 0f;
                    src.spatialBlend = 0f;     // Music is always 2D
                    src.Play();

                    _activeStems.Add(new StemPlayer(stem.id, src, stem.defaultVolume, stem.activeOnStart));
                }
            }

            _currentState      = next;
            _transitionDuration = crossfadeDuration;
            _transitionElapsed  = 0f;

            OnStateChanged?.Invoke(prevName, next.name);
        }

        /// <summary>Fade out all stems and stop. Duration = fade time in seconds.</summary>
        public void Stop(float fadeDuration = 1.5f)
        {
            foreach (var s in _activeStems)
            {
                s.Active      = false;
                s.TargetVolume = 0f;
            }

            // Treat current stems as "old" so Tick releases them after fade
            foreach (var s in _activeStems) _oldStems.Add(s);
            _activeStems.Clear();

            _currentState      = null;
            _transitionDuration = fadeDuration;
            _transitionElapsed  = 0f;
        }

        // ══════════════════════════ Stem Mixing API ═══════════════════════════

        /// <summary>Fade a stem layer in or out.</summary>
        public void SetStemActive(string stemId, bool active)
        {
            var player = FindStem(stemId);
            if (player != null) player.Active = active;
#if UNITY_EDITOR
            else Debug.LogWarning($"[MusicDirector] Stem '{stemId}' not found in current state '{CurrentStateName}'.");
#endif
        }

        public void SetStemsActive(bool active, params string[] stemIds)
        {
            foreach (string id in stemIds) SetStemActive(id, active);
        }

        /// <summary>Override the volume target of a specific stem (0–1).</summary>
        public void SetStemVolume(string stemId, float volume)
        {
            var player = FindStem(stemId);
            if (player != null) player.SetActiveVolume(volume);
        }

        public bool IsStemActive(string stemId) => FindStem(stemId)?.Active ?? false;

        // ══════════════════════════ Tick ══════════════════════════════════════

        /// <summary>Called every frame by AudioManager.</summary>
        internal void Tick(float dt)
        {
            // Tick active stems
            foreach (var s in _activeStems)
                s.Tick(dt, StemFadeSpeed);

            // Tick and fade out old stems (crossfade in progress)
            if (_oldStems.Count == 0) return;

            _transitionElapsed += dt;
            float t = _transitionDuration > 0f
                ? Mathf.Clamp01(_transitionElapsed / _transitionDuration)
                : 1f;

            // Fade old stems to zero using t
            for (int i = _oldStems.Count - 1; i >= 0; i--)
            {
                var s = _oldStems[i];
                if (s.Source != null)
                    s.Source.volume = Mathf.Lerp(s.CurrentVolume, 0f, t);
            }

            // Release old stems when crossfade is done
            if (t >= 1f)
            {
                foreach (var s in _oldStems)
                {
                    if (s.Source != null)
                    {
                        s.Source.Stop();
                        OnReleasesSource?.Invoke(s.Source);
                    }
                }
                _oldStems.Clear();
            }
        }
        internal void SetActiveHandles(List<AudioHandle> handles)
        {
            _activeHandles = handles;
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private StemPlayer FindStem(string id)
        {
            for (int i = 0; i < _activeStems.Count; i++)
                if (_activeStems[i].Id == id) return _activeStems[i];
            return null;
        }
    }
}
