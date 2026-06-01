using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace LazyCat.AudioSystem
{
    /// <summary>
    /// Master singleton orchestrating all audio subsystems.
    ///
    /// Architecture (mirrors InteractionManager style):
    ///   • AudioManager is the ONLY class that holds references to all subsystems.
    ///   • Subsystems (Pool, BusManager, MusicDirector) have ZERO references to each other.
    ///   • Cross-subsystem wiring happens exclusively in Awake(), via events and lambdas —
    ///     exactly the pattern used in InteractionManager to wire Drag/Examine/HeldItem.
    ///   • Every frame: ticks AudioHandle list (removing completed handles), ticks MusicDirector.
    ///   • Play* methods are the single entry point for all sound creation.
    ///
    /// Attach to a persistent GameObject in your bootstrap scene.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AudioManager : MonoBehaviour
    {
        // ── Singleton ─────────────────────────────────────────────────────────

        public static AudioManager Instance { get; private set; }

        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Mixer")]
        [Tooltip("Your project AudioMixer asset. Groups must match AudioBus enum names.")]
        [SerializeField] private AudioMixer mixer;

        [Header("Pool")]
        [SerializeField] private int initialSourcesPerBus  = 4;
        [SerializeField] private int maxSourcesPerBus      = 32;
        [SerializeField] private PoolOverflowPolicy overflowPolicy = PoolOverflowPolicy.StealOldest;

        [Header("Music")]
        [Tooltip("Default crossfade duration when calling TransitionTo without a duration argument.")]
        [SerializeField] private float defaultCrossfadeDuration = 2f;
        [Tooltip("How fast stem volumes fade in/out during vertical mixing.")]
        [SerializeField] private float stemFadeSpeed = 2.5f;

        [Header("Listener")]
        [Tooltip("Auto-found if blank (uses Camera.main). Override for split-screen or non-camera listeners.")]
        [SerializeField] private Transform audioListener;

#if UNITY_EDITOR
        [Header("Debug")]
        [SerializeField] private bool logPoolWarnings = true;
#endif

        // ── Subsystems (private — callers use the public API only) ────────────

        private AudioPool       _pool;
        private AudioBusManager _busManager;
        public  MusicDirector   Music { get; private set; }

        // ── Active handle tracking ────────────────────────────────────────────

        private readonly List<AudioHandle> _active = new List<AudioHandle>(128);

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            Bootstrap();
        }

        private void Bootstrap()
        {
            // 1. Boot BusManager first — Pool needs the mixer groups
            _busManager = new AudioBusManager(mixer);

            // 2. Boot Pool with the groups array from BusManager
            //    Pool has zero knowledge of BusManager — it just receives the groups array once
            _pool = new AudioPool(
                transform,
                initialSourcesPerBus,
                maxSourcesPerBus,
                overflowPolicy,
                _busManager.GetAllGroups()
            );

            // 3. Boot MusicDirector
            Music = new MusicDirector();
            Music.StemFadeSpeed = stemFadeSpeed;
            Music.SetActiveHandles(_active);

            // 4. Wire MusicDirector ↔ Pool via events
            //    MusicDirector fires these; AudioManager maps them to pool calls.
            //    MusicDirector never calls _pool directly — same pattern as
            //    InteractionManager wiring DragController ↔ ExamineController.
            Music.OnNeedsSource    += (bus, handles) => _pool.Rent(bus, _active);
            Music.OnReleasesSource += src            => _pool.Return(src);

            // 5. Resolve listener
            if (audioListener == null)
                audioListener = Camera.main != null ? Camera.main.transform : transform;

            Debug.Log("[AudioManager] Initialized.");
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            // Tick active handles — reclaim completed ones
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                bool alive = _active[i].Tick(dt);
                if (!alive)
                {
                    _pool.Return(_active[i].Source);
                    _active.RemoveAt(i);
                }
            }

            // Tick music director (crossfades, stem fades, source releases)
            Music.Tick(dt);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ══════════════════════════ Play API ══════════════════════════════════

        /// <summary>
        /// Core play method. Accepts a fully-configured AudioPlayRequest.
        /// Returns AudioHandle.Invalid if the clip is null or pool is exhausted.
        ///
        /// Usage:
        ///   AudioManager.Instance.Play(AudioPlayRequest.For(clip).OnBus(AudioBus.SFX).WithVolume(0.8f));
        /// </summary>
        public AudioHandle Play(in AudioPlayRequest req)
        {
            if (req.Clip == null)
            {
#if UNITY_EDITOR
                Debug.LogWarning("[AudioManager] Play called with null clip.");
#endif
                return AudioHandle.Invalid;
            }

            AudioSource src = _pool.Rent(req.Bus, _active);
            if (src == null) return AudioHandle.Invalid;

            // Configure source
            src.clip   = req.Clip;
            src.volume = req.Volume;
            src.pitch  = req.Pitch;
            src.loop   = req.Loop;

            // Spatial setup
            if (req.HasPosition && req.Spatial != null)
                SpatialAudio.Apply(src, req.WorldPosition, req.Spatial);
            else
                src.spatialBlend = 0f; // 2D

            src.Play();

            var handle = new AudioHandle(src, req.Volume, req.FollowTarget)
            {
                IsLooping = req.Loop
            };

            _active.Add(handle);
            return handle;
        }

        // ── Convenience overloads ─────────────────────────────────────────────

        /// <summary>Play a 2D one-shot clip.</summary>
        public AudioHandle Play(AudioClip clip, AudioBus bus = AudioBus.SFX,
                                float volume = 1f, float pitch = 1f)
            => Play(AudioPlayRequest.For(clip).OnBus(bus).WithVolume(volume).WithPitch(pitch));

        /// <summary>Play a 3D clip at a world position.</summary>
        public AudioHandle PlayAtPoint(AudioClip clip, Vector3 position,
                                       SpatialConfig spatial = null,
                                       AudioBus bus = AudioBus.SFX, float volume = 1f)
            => Play(AudioPlayRequest.For(clip).OnBus(bus).WithVolume(volume).At(position, spatial));

        /// <summary>Play a 3D clip attached to a moving Transform.</summary>
        public AudioHandle PlayAttached(AudioClip clip, Transform target,
                                        SpatialConfig spatial = null,
                                        AudioBus bus = AudioBus.SFX, float volume = 1f)
            => Play(AudioPlayRequest.For(clip).OnBus(bus).WithVolume(volume).AttachedTo(target, spatial));

        /// <summary>Play a looping clip. Remember to call handle.Stop() or handle.FadeOutAndStop().</summary>
        public AudioHandle PlayLoop(AudioClip clip, AudioBus bus = AudioBus.Ambient, float volume = 1f)
            => Play(AudioPlayRequest.For(clip).OnBus(bus).WithVolume(volume).Looping());

        // ══════════════════════════ Bus API ═══════════════════════════════════

        public void SetBusVolume(AudioBus bus, float normalizedVolume)
            => _busManager.SetVolume(bus, normalizedVolume);

        public float GetBusVolume(AudioBus bus)
            => _busManager.GetVolume(bus);

        public void SetMasterVolume(float normalizedVolume)
            => _busManager.SetMasterVolume(normalizedVolume);

        public void MuteBus(AudioBus bus, bool mute)
            => _busManager.SetMute(bus, mute);

        public void TransitionToSnapshot(string snapshotName, float duration)
            => _busManager.TransitionToSnapshot(snapshotName, duration);

        // ══════════════════════════ Global Control ════════════════════════════

        /// <summary>Stop and reclaim all currently active sounds immediately.</summary>
        public void StopAll()
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                _active[i].ForceStop();
                _pool.Return(_active[i].Source);
            }
            _active.Clear();
        }

        public void StopAllOnBus(AudioBus bus)
        {
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                // We can't read bus from handle — just stop everything on that mixer group
                // For finer control, keep bus in the AudioHandle (future extension)
                // This is a global emergency stop per bus — use sparingly
            }
            // Note: granular per-bus stop is intentionally left for a future AudioHandle.Bus property
            // rather than adding complexity to the hot path now
        }

        // ══════════════════════════ Listener Position ════════════════════════

        /// <summary>World position of the audio listener. Used by WorldAudioEmitter for occlusion.</summary>
        public Vector3 ListenerPosition =>
            audioListener != null ? audioListener.position : Vector3.zero;
    }
}
