using UnityEngine;

namespace LazyCat.AudioSystem
{
    public class AudioZone : MonoBehaviour
    {
        [Header("Ambience")]
        [SerializeField] private AudioClip clip;
        [SerializeField] private AudioBus bus = AudioBus.Ambient;
        [Range(0f, 1f)]
        [SerializeField] private float volume = 1f;
        [SerializeField] private float fadeIn = 1.5f;
        [SerializeField] private float fadeOut = 1.5f;

        [Header("Zone Shape")]
        [SerializeField] private TriggerShape shape = TriggerShape.Box;
        [SerializeField] private Vector3 center = Vector3.zero;
        [SerializeField] private Vector3 boxSize = Vector3.one * 5f;
        [SerializeField] private float radius = 3f;
        [SerializeField] private float height = 4f;
        [SerializeField] private CapsuleDir capsuleDir = CapsuleDir.Y;

        [Header("Filter")]
        [SerializeField] private string targetTag = "Player";
        [SerializeField] private bool useLayerMask = false;
        [SerializeField] private LayerMask zoneLayers = ~0;

        [Header("Gizmo")]
        [SerializeField] private GizmoShowMode gizmoShowMode = GizmoShowMode.Always;
        [SerializeField] private Color gizmoColor = new Color(0.2f, 0.6f, 1f, 1f);
        [SerializeField] private bool gizmoDrawFill = true;
        [SerializeField] private float gizmoFillAlpha = 0.12f;
        [SerializeField] private bool gizmoDrawWire = true;
        [SerializeField] private float gizmoWireAlpha = 0.85f;
        [SerializeField] private float gizmoSelectedBrightness = 1.6f;

        private AudioHandle _handle;
        private static AudioZone _currentZone;

        // ── Lifecycle ──────────────────────────────────────────────────

        private void Awake() => ApplyCollider();

        private void OnDisable() => FadeOut();

        // ── Trigger ───────────────────────────────────────────────────

        private void OnTriggerEnter(Collider other)
        {
            if (!PassesFilter(other)) return;
            if (_currentZone == this) return;

            if (_currentZone != null)
                _currentZone.FadeOut();

            _currentZone = this;
            FadeIn();
        }

        private void OnTriggerExit(Collider other)
        {
            if (!PassesFilter(other)) return;
            if (_currentZone != this) return;

            FadeOut();
            _currentZone = null;
        }

        // ── Audio ─────────────────────────────────────────────────────

        private void FadeIn()
        {
            if (clip == null || AudioManager.Instance == null) return;

            _handle = AudioManager.Instance.Play(
                AudioPlayRequest.For(clip)
                    .OnBus(bus)
                    .WithVolume(0f)
                    .Looping()
            );

            _handle.FadeTo(volume, fadeIn);
        }

        private void FadeOut()
        {
            if (_handle == null || !_handle.IsValid) return;
            _handle.FadeOutAndStop(fadeOut);
            _handle = null;
        }

        // ── Filter ────────────────────────────────────────────────────

        private bool PassesFilter(Collider other)
        {
            if (!string.IsNullOrEmpty(targetTag) && !other.CompareTag(targetTag)) return false;
            if (useLayerMask && (zoneLayers & (1 << other.gameObject.layer)) == 0) return false;
            return true;
        }

        // ── Collider ──────────────────────────────────────────────────

        private void ApplyCollider()
        {
            foreach (var c in GetComponents<Collider>())
                DestroyImmediate(c);

            switch (shape)
            {
                case TriggerShape.Box:
                    var box = gameObject.AddComponent<BoxCollider>();
                    box.isTrigger = true;
                    box.center = center;
                    box.size = boxSize;
                    break;

                case TriggerShape.Sphere:
                    var sph = gameObject.AddComponent<SphereCollider>();
                    sph.isTrigger = true;
                    sph.center = center;
                    sph.radius = radius;
                    break;

                case TriggerShape.Capsule:
                case TriggerShape.Cylinder:
                    var cap = gameObject.AddComponent<CapsuleCollider>();
                    cap.isTrigger = true;
                    cap.center = center;
                    cap.radius = radius;
                    cap.height = height;
                    cap.direction = (int)capsuleDir;
                    break;
            }
        }

        // ── Gizmos ────────────────────────────────────────────────────

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (gizmoShowMode == GizmoShowMode.Always)
                DrawGizmo(false);
        }

        private void OnDrawGizmosSelected()
        {
            if (gizmoShowMode != GizmoShowMode.Never)
                DrawGizmo(true);
        }

        private void DrawGizmo(bool selected)
        {
            float brightness = selected ? gizmoSelectedBrightness : 1f;

            Color base_ = new Color(
                Mathf.Clamp01(gizmoColor.r * brightness),
                Mathf.Clamp01(gizmoColor.g * brightness),
                Mathf.Clamp01(gizmoColor.b * brightness),
                1f);

            Color fill = new Color(base_.r, base_.g, base_.b, gizmoFillAlpha);
            Color wire = new Color(base_.r, base_.g, base_.b, Mathf.Clamp01(gizmoWireAlpha * brightness));

            switch (shape)
            {
                case TriggerShape.Box: DrawBox(fill, wire); break;
                case TriggerShape.Sphere: DrawSphere(fill, wire); break;
                case TriggerShape.Capsule:
                case TriggerShape.Cylinder: DrawCapsule(fill, wire); break;
            }

            Gizmos.matrix = Matrix4x4.identity;
        }

        private void DrawBox(Color fill, Color wire)
        {
            Gizmos.matrix = Matrix4x4.TRS(
                transform.TransformPoint(center),
                transform.rotation,
                transform.lossyScale);

            if (gizmoDrawFill) { Gizmos.color = fill; Gizmos.DrawCube(Vector3.zero, boxSize); }
            if (gizmoDrawWire) { Gizmos.color = wire; Gizmos.DrawWireCube(Vector3.zero, boxSize); }
        }

        private void DrawSphere(Color fill, Color wire)
        {
            Gizmos.matrix = Matrix4x4.identity;
            Vector3 wpos = transform.TransformPoint(center);
            float s = Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);

            if (gizmoDrawFill) { Gizmos.color = fill; Gizmos.DrawSphere(wpos, radius * s); }
            if (gizmoDrawWire) { Gizmos.color = wire; Gizmos.DrawWireSphere(wpos, radius * s); }
        }

        private void DrawCapsule(Color fill, Color wire)
        {
            Gizmos.matrix = Matrix4x4.identity;

            float s = Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
            float r = radius * s;
            float halfH = Mathf.Max(height * 0.5f - radius, 0f) * transform.lossyScale.y;
            Vector3 wCenter = transform.TransformPoint(center);

            Vector3 axis = capsuleDir == CapsuleDir.X ? transform.right
                         : capsuleDir == CapsuleDir.Y ? transform.up
                         : transform.forward;

            Vector3 top = wCenter + axis * halfH;
            Vector3 bot = wCenter - axis * halfH;

            if (gizmoDrawFill)
            {
                Gizmos.color = fill;
                Gizmos.DrawSphere(top, r);
                Gizmos.DrawSphere(bot, r);
                Vector3 bodySize = capsuleDir == CapsuleDir.X ? new Vector3(halfH * 2f, r * 2f, r * 2f)
                                 : capsuleDir == CapsuleDir.Y ? new Vector3(r * 2f, halfH * 2f, r * 2f)
                                 : new Vector3(r * 2f, r * 2f, halfH * 2f);
                Gizmos.DrawCube(wCenter, bodySize);
            }

            if (gizmoDrawWire)
            {
                Gizmos.color = wire;
                Gizmos.DrawWireSphere(top, r);
                Gizmos.DrawWireSphere(bot, r);
                Vector3 right = Vector3.Cross(axis, Vector3.up);
                if (right.sqrMagnitude < 0.001f) right = Vector3.Cross(axis, Vector3.forward);
                right.Normalize();
                Vector3 fwd = Vector3.Cross(axis, right).normalized;
                foreach (var p in new[] { right, -right, fwd, -fwd })
                    Gizmos.DrawLine(top + p * r, bot + p * r);
            }
        }
#endif
    }
}