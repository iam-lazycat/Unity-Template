using UnityEngine;
using UnityEngine.Audio;

namespace LazyCat.AudioSystem
{
    // ══════════════════════════════════════════════════════════════════════════════
    // ENUMS
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Routing buses. Names must exactly match your AudioMixer group names.
    /// Add/remove buses here — AudioBusManager and AudioPool auto-adapt.
    /// </summary>
    public enum AudioBus { Master, Music, SFX, Ambient, UI, Voice }

    /// <summary>How a dropped sound behaves at max pool capacity.</summary>
    public enum PoolOverflowPolicy
    {
        /// <summary>Silently discard the play request.</summary>
        Discard,
        /// <summary>Steal and re-use the oldest active source on the same bus.</summary>
        StealOldest,
    }

    // ══════════════════════════════════════════════════════════════════════════════
    // PLAY CONTEXT  —  readonly struct, zero heap allocation
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Passed to AudioManager.Play* methods to configure a sound.
    /// Build one with the fluent API:
    ///   AudioPlayRequest.At(clip).Bus(AudioBus.SFX).Volume(0.8f).Pitch(1.1f)
    /// </summary>
    public readonly struct AudioPlayRequest
    {
        public readonly AudioClip     Clip;
        public readonly AudioBus      Bus;
        public readonly float         Volume;
        public readonly float         Pitch;
        public readonly bool          Loop;
        public readonly Vector3       WorldPosition;   // zero = 2D
        public readonly Transform     FollowTarget;    // non-null = attached
        public readonly SpatialConfig Spatial;         // null = 2D flat
        public readonly bool          HasPosition;

        private AudioPlayRequest(AudioClip clip, AudioBus bus, float volume, float pitch,
                                 bool loop, Vector3 pos, bool hasPos,
                                 Transform follow, SpatialConfig spatial)
        {
            Clip          = clip;
            Bus           = bus;
            Volume        = volume;
            Pitch         = pitch;
            Loop          = loop;
            WorldPosition = pos;
            HasPosition   = hasPos;
            FollowTarget  = follow;
            Spatial       = spatial;
        }

        // ── Fluent builder ────────────────────────────────────────────────────

        public static AudioPlayRequest For(AudioClip clip) =>
            new AudioPlayRequest(clip, AudioBus.SFX, 1f, 1f, false, Vector3.zero, false, null, null);

        public AudioPlayRequest OnBus(AudioBus bus) =>
            new AudioPlayRequest(Clip, bus, Volume, Pitch, Loop, WorldPosition, HasPosition, FollowTarget, Spatial);

        public AudioPlayRequest WithVolume(float v) =>
            new AudioPlayRequest(Clip, Bus, Mathf.Clamp01(v), Pitch, Loop, WorldPosition, HasPosition, FollowTarget, Spatial);

        public AudioPlayRequest WithPitch(float p) =>
            new AudioPlayRequest(Clip, Bus, Volume, p, Loop, WorldPosition, HasPosition, FollowTarget, Spatial);

        public AudioPlayRequest Looping() =>
            new AudioPlayRequest(Clip, Bus, Volume, Pitch, true, WorldPosition, HasPosition, FollowTarget, Spatial);

        public AudioPlayRequest At(Vector3 worldPos, SpatialConfig spatialConfig = null) =>
            new AudioPlayRequest(Clip, Bus, Volume, Pitch, Loop, worldPos, true, FollowTarget, spatialConfig ?? SpatialConfig.Default3D);

        public AudioPlayRequest AttachedTo(Transform target, SpatialConfig spatialConfig = null) =>
            new AudioPlayRequest(Clip, Bus, Volume, Pitch, Loop, target.position, true, target, spatialConfig ?? SpatialConfig.Default3D);
    }

    // ══════════════════════════════════════════════════════════════════════════════
    // SPATIAL CONFIG  —  class (shared/reused, not per-call)
    // ══════════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Reusable 3D audio configuration. Create instances once and share across many sounds.
    /// Assign via Inspector on WorldAudioEmitter or pass inline to AudioPlayRequest.
    /// </summary>
    [System.Serializable]
    public class SpatialConfig
    {
        [Range(0f, 1f)]   public float            spatialBlend        = 1f;
        public float                               minDistance         = 1f;
        public float                               maxDistance         = 40f;
        public AudioRolloffMode                    rolloffMode         = AudioRolloffMode.Logarithmic;
        [Range(0f, 360f)] public float             spread              = 0f;
        [Range(0f, 1f)]   public float             dopplerLevel        = 0.5f;

        [Header("Occlusion")]
        public bool                                enableOcclusion     = true;
        public LayerMask                           occlusionMask       = ~0;
        [Range(0f, 1f)]   public float             occludedVolume      = 0.15f;
        public float                               occlusionSmoothSpeed = 6f;

        // ── Presets ───────────────────────────────────────────────────────────

        public static readonly SpatialConfig Default2D = new SpatialConfig
            { spatialBlend = 0f, enableOcclusion = false };

        public static readonly SpatialConfig Default3D = new SpatialConfig();

        public static readonly SpatialConfig Close = new SpatialConfig
            { minDistance = 0.5f, maxDistance = 12f };

        public static readonly SpatialConfig Wide = new SpatialConfig
            { minDistance = 4f, maxDistance = 120f, enableOcclusion = false };
    }
}
