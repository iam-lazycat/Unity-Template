using UnityEngine;

namespace StudioAudio
{
    /// <summary>
    /// Component for any world object that emits persistent or recurring 3D audio —
    /// ambient sound sources, machinery, fire, wind zones, etc.
    ///
    /// Mirrors the pattern of WorldDraggable / WorldExaminable:
    ///   • Owns its own audio configuration (SpatialConfig in Inspector).
    ///   • Manages its own AudioHandle lifecycle.
    ///   • Talks to AudioManager only via the public Play API — no pool or bus knowledge.
    ///
    /// Occlusion is polled every occlusionUpdateInterval seconds and applied via
    /// smooth lerp — same approach as the rest of the project's framerate-independent
    /// lerps (MoveTowards, SmoothDamp).
    ///
    /// Zero allocation in the poll path: no array creation, no GetComponent calls.
    /// </summary>
    public class WorldAudioEmitter : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────────

        [Header("Audio")]
        [SerializeField] private AudioClip   clip;
        [SerializeField] private AudioBus    bus              = AudioBus.Ambient;
        [Range(0f, 1f)]
        [SerializeField] private float       volume           = 1f;
        [SerializeField] private bool        playOnAwake      = true;
        [SerializeField] private bool        loop             = true;

        [Header("3D Spatial")]
        [SerializeField] private SpatialConfig spatialConfig  = new SpatialConfig();

        [Header("Occlusion (requires SpatialConfig.enableOcclusion = true)")]
        [Tooltip("How often to cast occlusion rays. Lower = smoother but more expensive.")]
        [SerializeField] private float       occlusionInterval  = 0.08f;
        [Tooltip("Use 5-ray multi-cast for smoother occlusion through thin geometry.")]
        [SerializeField] private bool        multiRayOcclusion  = false;

#if UNITY_EDITOR
        [Header("Debug")]
        [SerializeField] private bool        drawOcclusionRay   = false;
#endif

        // ── State ─────────────────────────────────────────────────────────────

        private AudioHandle _handle;
        private float       _occlusionPollTimer;
        private float       _currentOcclusionFactor = 1f;   // smoothed, 0–1

        // ── Public state ──────────────────────────────────────────────────────

        public bool IsPlaying => _handle != null && _handle.IsValid;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void OnEnable()
        {
            if (playOnAwake) Play();
        }

        private void OnDisable()
        {
            Stop();
        }

        private void Update()
        {
            if (!IsPlaying || !spatialConfig.enableOcclusion) return;

            _occlusionPollTimer += Time.deltaTime;
            if (_occlusionPollTimer < occlusionInterval) return;
            _occlusionPollTimer = 0f;

            UpdateOcclusion();
        }

        // ── Public API ────────────────────────────────────────────────────────

        public void Play()
        {
            if (AudioManager.Instance == null || clip == null) return;
            if (IsPlaying) return;

            _handle = AudioManager.Instance.Play(
                AudioPlayRequest.For(clip)
                    .OnBus(bus)
                    .WithVolume(volume)
                    .At(transform.position, spatialConfig)
                    .Looping()
            );

            // Correct: loop flag applied but handle IsLooping also set
            if (_handle.IsValid)
                _handle.IsLooping = loop;
        }

        public void Stop()
        {
            if (_handle == null || !_handle.IsValid) return;
            _handle.Stop();
            _handle = null;
        }

        public void FadeOut(float duration)
        {
            if (_handle == null || !_handle.IsValid) return;
            _handle.FadeOutAndStop(duration);
            _handle = null;
        }

        public void SetVolume(float v)
        {
            volume = Mathf.Clamp01(v);
            if (_handle != null && _handle.IsValid)
                _handle.SetVolume(volume * _currentOcclusionFactor);
        }

        // ── Private ───────────────────────────────────────────────────────────

        private void UpdateOcclusion()
        {
            if (AudioManager.Instance == null) return;

            Vector3 listenerPos = AudioManager.Instance.ListenerPosition;
            Vector3 sourcePos   = transform.position;

            float target = multiRayOcclusion
                ? SpatialAudio.CalculateOcclusionMultiRay(sourcePos, listenerPos, spatialConfig)
                : SpatialAudio.CalculateOcclusion(sourcePos, listenerPos, spatialConfig);

            // Smooth toward the new occlusion factor — framerate-independent
            _currentOcclusionFactor = Mathf.MoveTowards(
                _currentOcclusionFactor,
                target,
                spatialConfig.occlusionSmoothSpeed * occlusionInterval
            );

            if (_handle != null && _handle.IsValid)
                _handle.SetVolume(volume * _currentOcclusionFactor);

#if UNITY_EDITOR
            if (drawOcclusionRay)
            {
                Color c = _currentOcclusionFactor > 0.5f ? Color.green : Color.red;
                Debug.DrawLine(sourcePos, listenerPos, c, occlusionInterval);
            }
#endif
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (spatialConfig == null) return;
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, spatialConfig.minDistance);
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.1f);
            Gizmos.DrawWireSphere(transform.position, spatialConfig.maxDistance);
        }
#endif
    }
}
