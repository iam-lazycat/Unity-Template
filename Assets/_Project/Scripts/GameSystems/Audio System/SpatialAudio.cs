using UnityEngine;

namespace LazyCat.AudioSystem
{
    /// <summary>
    /// Pure utility class: no state, no MonoBehaviour, no singleton.
    ///
    /// Responsibilities:
    ///   1. Apply SpatialConfig to an AudioSource.
    ///   2. Calculate occlusion factor between a source and listener.
    ///
    /// The AudioManager calls Apply() once on Play.
    /// WorldAudioEmitter calls CalculateOcclusion() every N frames for live objects.
    ///
    /// All methods are static — zero allocation, zero instance overhead.
    /// </summary>
    public static class SpatialAudio
    {
        // ══════════════════════════ Apply ════════════════════════════════════

        /// <summary>
        /// Position and configure an AudioSource for 3D playback.
        /// Call once at play time — occlusion is updated separately via WorldAudioEmitter.
        /// </summary>
        public static void Apply(AudioSource src, Vector3 worldPosition, SpatialConfig cfg)
        {
            if (src == null || cfg == null) return;

            src.transform.position = worldPosition;
            src.spatialBlend       = cfg.spatialBlend;
            src.minDistance        = cfg.minDistance;
            src.maxDistance        = cfg.maxDistance;
            src.rolloffMode        = cfg.rolloffMode;
            src.spread             = cfg.spread;
            src.dopplerLevel       = cfg.dopplerLevel;
        }

        // ══════════════════════════ Occlusion ════════════════════════════════

        /// <summary>
        /// Single-ray occlusion check: listener → source.
        /// Returns 1.0 (clear) to cfg.occludedVolume (fully blocked).
        /// </summary>
        public static float CalculateOcclusion(Vector3 sourcePos, Vector3 listenerPos, SpatialConfig cfg)
        {
            if (cfg == null || !cfg.enableOcclusion) return 1f;

            Vector3 dir  = sourcePos - listenerPos;
            float   dist = dir.magnitude;
            if (dist < 0.01f) return 1f;

            bool hit = Physics.Raycast(listenerPos, dir / dist, dist, cfg.occlusionMask,
                                       QueryTriggerInteraction.Ignore);
            return hit ? cfg.occludedVolume : 1f;
        }

        /// <summary>
        /// Multi-ray occlusion: samples N points on a sphere around the source.
        /// More expensive but produces smooth shadowing through thin walls.
        /// </summary>
        public static float CalculateOcclusionMultiRay(Vector3 sourcePos, Vector3 listenerPos,
                                                        SpatialConfig cfg, float sourceRadius = 0.4f)
        {
            if (cfg == null || !cfg.enableOcclusion) return 1f;

            // 5 sample points: centre + 4 cardinal offsets on the source sphere
            // Stack-allocated via inline calculation — no array allocation
            int clear = 0;
            const int total = 5;

            clear += RayClear(listenerPos, sourcePos,                              cfg) ? 1 : 0;
            clear += RayClear(listenerPos, sourcePos + Vector3.up    * sourceRadius, cfg) ? 1 : 0;
            clear += RayClear(listenerPos, sourcePos + Vector3.down  * sourceRadius, cfg) ? 1 : 0;
            clear += RayClear(listenerPos, sourcePos + Vector3.left  * sourceRadius, cfg) ? 1 : 0;
            clear += RayClear(listenerPos, sourcePos + Vector3.right * sourceRadius, cfg) ? 1 : 0;

            float clearRatio = (float)clear / total;
            return Mathf.Lerp(cfg.occludedVolume, 1f, clearRatio);
        }

        // ── Private helpers ───────────────────────────────────────────────────

        private static bool RayClear(Vector3 from, Vector3 to, SpatialConfig cfg)
        {
            Vector3 dir  = to - from;
            float   dist = dir.magnitude;
            if (dist < 0.001f) return true;

            return !Physics.Raycast(from, dir / dist, dist, cfg.occlusionMask,
                                    QueryTriggerInteraction.Ignore);
        }
    }
}
