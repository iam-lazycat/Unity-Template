using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace LazyCat
{
    public enum TriggerShape    { Box, Sphere, Capsule, Cylinder, Mesh }
    public enum GizmoShowMode   { Always, SelectedOnly, Never }
    public enum CapsuleDir      { X = 0, Y = 1, Z = 2 }

    [AddComponentMenu("LazyCat/Trigger Zone")]
    public class TriggerZone : MonoBehaviour
    {
        // ─────────────────────────────────────────────────────────────────
        //  SHAPE
        // ─────────────────────────────────────────────────────────────────

        [SerializeField] public TriggerShape shape = TriggerShape.Box;

        // Box
        [SerializeField] public Vector3 boxCenter = Vector3.zero;
        [SerializeField] public Vector3 boxSize   = Vector3.one;

        // Sphere
        [SerializeField] public Vector3 sphereCenter = Vector3.zero;
        [SerializeField] public float   sphereRadius = 0.5f;

        // Capsule
        [SerializeField] public Vector3    capsuleCenter    = Vector3.zero;
        [SerializeField] public float      capsuleRadius    = 0.5f;
        [SerializeField] public float      capsuleHeight    = 2f;
        [SerializeField] public CapsuleDir capsuleDirection = CapsuleDir.Y;

        // Cylinder  (uses CapsuleCollider but gizmo shows as cylinder)
        [SerializeField] public Vector3 cylinderCenter    = Vector3.zero;
        [SerializeField] public float   cylinderRadius    = 0.5f;
        [SerializeField] public float   cylinderHeight    = 2f;
        [SerializeField] public CapsuleDir cylinderDirection = CapsuleDir.Y;

        // Mesh
        [SerializeField] public Mesh     meshTrigger       = null;
        [SerializeField] public Vector3  meshCenter        = Vector3.zero;
        [SerializeField] public bool     meshConvex        = true;
        [SerializeField] public PhysicsMaterialCombine meshMaterialCombine = PhysicsMaterialCombine.Average;

        // ─────────────────────────────────────────────────────────────────
        //  FILTER
        // ─────────────────────────────────────────────────────────────────

        [SerializeField] public string  targetTag      = "Player";
        [SerializeField] public bool    useLayerMask   = false;
        [SerializeField] public LayerMask triggerLayers = ~0;

        // ─────────────────────────────────────────────────────────────────
        //  BEHAVIOUR
        // ─────────────────────────────────────────────────────────────────

        [SerializeField] public bool  enabled_         = true;   // toggle zone on/off

        // Stay
        [SerializeField] public float stayThreshold    = 2f;
        [SerializeField] public bool  stayRepeat       = false;

        // Cooldown / limits
        [SerializeField] public float reEnterCooldown  = 0f;
        [SerializeField] public int   maxEnterCount    = 0;      // 0 = unlimited

        // One-shot: disable after first trigger
        [SerializeField] public bool  disableAfterFirstEnter = false;
        [SerializeField] public bool  disableAfterFirstStay  = false;
        [SerializeField] public bool  disableAfterFirstExit  = false;

        // ─────────────────────────────────────────────────────────────────
        //  EVENTS
        // ─────────────────────────────────────────────────────────────────

        public UnityEvent OnFirstEnter;
        public UnityEvent OnEnter;
        public UnityEvent OnStay;
        public UnityEvent OnExit;
        public UnityEvent OnLimitReached;
        public UnityEvent OnZoneEnabled;
        public UnityEvent OnZoneDisabled;

        // ─────────────────────────────────────────────────────────────────
        //  GIZMO SETTINGS
        // ─────────────────────────────────────────────────────────────────

        [SerializeField] public GizmoShowMode gizmoShowMode  = GizmoShowMode.Always;
        [SerializeField] public Color         gizmoColor     = new Color(0.2f, 1f, 0.45f, 1f);
        [SerializeField] public bool          gizmoDrawFill  = true;
        [SerializeField] public float         gizmoFillAlpha = 0.12f;
        [SerializeField] public bool          gizmoDrawWire  = true;
        [SerializeField] public float         gizmoWireAlpha = 0.85f;
        // selected multiplier — makes gizmo pop when object is selected
        [SerializeField] public float         gizmoSelectedBrightness = 1.6f;

        // ─────────────────────────────────────────────────────────────────
        //  RUNTIME STATE
        // ─────────────────────────────────────────────────────────────────

        private readonly HashSet<int>               _inside       = new HashSet<int>();
        private readonly Dictionary<int, Coroutine> _stayRoutines = new Dictionary<int, Coroutine>();

        private bool  _hasEnteredOnce = false;
        private int   _enterCount     = 0;
        private bool  _limited        = false;
        private float _cooldownUntil  = -1f;

        // exposed read-only
        public int  EnterCount     => _enterCount;
        public bool HasEnteredOnce => _hasEnteredOnce;
        public bool IsLimited      => _limited;

        // ─────────────────────────────────────────────────────────────────
        //  UNITY MESSAGES
        // ─────────────────────────────────────────────────────────────────

        private void Awake() => ApplyShape();

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (ColliderTypeIsCorrect())
                ApplyShapeProperties();
            else
                UnityEditor.EditorApplication.delayCall += () =>
                {
                    if (this == null) return;
                    ApplyShape();
                };
        }
#endif

        private bool ColliderTypeIsCorrect()
        {
            var col = GetComponent<Collider>();
            if (col == null) return false;
            switch (shape)
            {
                case TriggerShape.Box:      return col is BoxCollider;
                case TriggerShape.Sphere:   return col is SphereCollider;
                case TriggerShape.Capsule:  return col is CapsuleCollider;
                case TriggerShape.Cylinder: return col is CapsuleCollider;
                case TriggerShape.Mesh:     return col is MeshCollider;
                default: return false;
            }
        }

        // Update properties only — no destroy/add, safe inside OnValidate
        private void ApplyShapeProperties()
        {
            var col = GetComponent<Collider>();
            if (col == null) return;
            col.isTrigger = true;

            switch (shape)
            {
                case TriggerShape.Box when col is BoxCollider box:
                    box.center = boxCenter;
                    box.size   = boxSize;
                    break;
                case TriggerShape.Sphere when col is SphereCollider sph:
                    sph.center = sphereCenter;
                    sph.radius = sphereRadius;
                    break;
                case TriggerShape.Capsule when col is CapsuleCollider cap:
                    cap.center    = capsuleCenter;
                    cap.radius    = capsuleRadius;
                    cap.height    = capsuleHeight;
                    cap.direction = (int)capsuleDirection;
                    break;
                case TriggerShape.Cylinder when col is CapsuleCollider cyl:
                    cyl.center    = cylinderCenter;
                    cyl.radius    = cylinderRadius;
                    cyl.height    = cylinderHeight;
                    cyl.direction = (int)cylinderDirection;
                    break;
                case TriggerShape.Mesh when col is MeshCollider msh:
                    msh.convex     = meshConvex;
                    msh.sharedMesh = meshTrigger;
                    break;
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!enabled_) return;
            if (!PassesFilter(other)) return;
            if (_inside.Add(other.GetInstanceID()))
                HandleEnter(other.GetInstanceID());
        }

        private void OnTriggerExit(Collider other)
        {
            if (!PassesFilter(other)) return;
            if (_inside.Remove(other.GetInstanceID()))
                HandleExit(other.GetInstanceID());
        }

        // ─────────────────────────────────────────────────────────────────
        //  CORE LOGIC
        // ─────────────────────────────────────────────────────────────────

        private void HandleEnter(int id)
        {
            if (_cooldownUntil > 0f && Time.time < _cooldownUntil) return;
            if (_limited) return;

            _enterCount++;

            if (!_hasEnteredOnce)
            {
                _hasEnteredOnce = true;
                OnFirstEnter.Invoke();

                if (disableAfterFirstEnter) { SetEnabled(false); return; }
            }

            OnEnter.Invoke();

            if (stayThreshold > 0f)
            {
                StopStayRoutine(id);
                _stayRoutines[id] = StartCoroutine(StayRoutine(id));
            }

            if (maxEnterCount > 0 && _enterCount >= maxEnterCount)
            {
                _limited = true;
                OnLimitReached.Invoke();
            }
        }

        private void HandleExit(int id)
        {
            StopStayRoutine(id);
            OnExit.Invoke();

            if (disableAfterFirstExit) { SetEnabled(false); return; }
            if (reEnterCooldown > 0f)  _cooldownUntil = Time.time + reEnterCooldown;
        }

        private IEnumerator StayRoutine(int id)
        {
            yield return new WaitForSeconds(stayThreshold);
            OnStay.Invoke();

            if (disableAfterFirstStay) { SetEnabled(false); yield break; }

            if (stayRepeat)
            {
                while (true)
                {
                    yield return new WaitForSeconds(stayThreshold);
                    OnStay.Invoke();
                }
            }
        }

        private void StopStayRoutine(int id)
        {
            if (_stayRoutines.TryGetValue(id, out var c))
            {
                if (c != null) StopCoroutine(c);
                _stayRoutines.Remove(id);
            }
        }

        private bool PassesFilter(Collider other)
        {
            if (!string.IsNullOrEmpty(targetTag) && other.tag != targetTag) return false;
            if (useLayerMask && (triggerLayers & (1 << other.gameObject.layer)) == 0) return false;
            return true;
        }

        // ─────────────────────────────────────────────────────────────────
        //  PUBLIC API
        // ─────────────────────────────────────────────────────────────────

        // ── Enable / Disable ─────────────────────────────────────────────

        /// <summary>Enable or disable the zone.</summary>
        public void SetEnabled(bool value)
        {
            enabled_ = value;
            if (value) OnZoneEnabled.Invoke();
            else       OnZoneDisabled.Invoke();
        }

        /// <summary>Enable the zone. Callable from UnityEvents.</summary>
        public void EnableZone()  => SetEnabled(true);

        /// <summary>Disable the zone. Callable from UnityEvents.</summary>
        public void DisableZone() => SetEnabled(false);

        /// <summary>Toggle zone on/off.</summary>
        public void ToggleZone()  => SetEnabled(!enabled_);

        // ── Reset ────────────────────────────────────────────────────────

        /// <summary>Full reset — clears enter count, first-enter flag, cooldown, stay timers.</summary>
        public void ResetZone()
        {
            _hasEnteredOnce = false;
            _enterCount     = 0;
            _limited        = false;
            _cooldownUntil  = -1f;

            foreach (var c in _stayRoutines.Values)
                if (c != null) StopCoroutine(c);

            _stayRoutines.Clear();
            _inside.Clear();
        }

        /// <summary>Reset only the enter count (keeps first-enter flag).</summary>
        public void ResetEnterCount() => _enterCount = 0;

        /// <summary>Reset only the first-enter flag so OnFirstEnter can fire again.</summary>
        public void ResetFirstEnter() => _hasEnteredOnce = false;

        /// <summary>Clear the cooldown timer immediately.</summary>
        public void ClearCooldown() => _cooldownUntil = -1f;

        /// <summary>Unlock the zone if it hit its enter limit.</summary>
        public void UnlockLimit() => _limited = false;

        // ── Cooldown ─────────────────────────────────────────────────────

        /// <summary>Manually start the cooldown timer.</summary>
        public void TriggerCooldown()
        {
            if (reEnterCooldown > 0f)
                _cooldownUntil = Time.time + reEnterCooldown;
        }

        /// <summary>Set a one-time custom cooldown duration.</summary>
        public void TriggerCooldown(float duration) => _cooldownUntil = Time.time + duration;

        // ── Limits ───────────────────────────────────────────────────────

        /// <summary>Change max enter count at runtime. Pass 0 for unlimited.</summary>
        public void SetMaxEnterCount(int count)
        {
            maxEnterCount = count;
            _limited      = count > 0 && _enterCount >= count;
        }

        // ── Stay ─────────────────────────────────────────────────────────

        /// <summary>Change stay threshold at runtime.</summary>
        public void SetStayThreshold(float seconds) => stayThreshold = Mathf.Max(0f, seconds);

        // ── Shape ────────────────────────────────────────────────────────

        /// <summary>Switch shape at runtime and rebuild the collider.</summary>
        public void SetShape(TriggerShape newShape)
        {
            shape = newShape;
            ApplyShape();
        }

        /// <summary>Resize box trigger at runtime.</summary>
        public void SetBoxSize(Vector3 size)
        {
            boxSize = size;
            if (shape == TriggerShape.Box) ApplyShapeProperties();
        }

        /// <summary>Resize sphere trigger at runtime.</summary>
        public void SetSphereRadius(float radius)
        {
            sphereRadius = radius;
            if (shape == TriggerShape.Sphere) ApplyShapeProperties();
        }

        /// <summary>Resize capsule trigger at runtime.</summary>
        public void SetCapsuleSize(float radius, float height)
        {
            capsuleRadius = radius;
            capsuleHeight = height;
            if (shape == TriggerShape.Capsule) ApplyShapeProperties();
        }

        /// <summary>Move the zone's collider center offset at runtime.</summary>
        public void SetCenter(Vector3 center)
        {
            boxCenter      = center;
            sphereCenter   = center;
            capsuleCenter  = center;
            cylinderCenter = center;
            meshCenter     = center;
            ApplyShapeProperties();
        }

        // ── Filter ───────────────────────────────────────────────────────

        /// <summary>Change the target tag filter at runtime.</summary>
        public void SetTargetTag(string tag) => targetTag = tag;

        /// <summary>Clear tag filter so zone reacts to everything.</summary>
        public void ClearTagFilter() => targetTag = string.Empty;

        // ── Query ────────────────────────────────────────────────────────

        /// <summary>Is a collider with this instance ID currently inside the zone?</summary>
        public bool IsInside(int instanceID) => _inside.Contains(instanceID);

        /// <summary>Is this collider currently inside the zone?</summary>
        public bool IsInside(Collider col) => _inside.Contains(col.GetInstanceID());

        /// <summary>How many objects are currently inside the zone.</summary>
        public int InsideCount => _inside.Count;

        /// <summary>Is the zone currently in cooldown?</summary>
        public bool IsOnCooldown => _cooldownUntil > 0f && Time.time < _cooldownUntil;

        /// <summary>Remaining cooldown seconds. 0 if not on cooldown.</summary>
        public float CooldownRemaining => Mathf.Max(0f, _cooldownUntil - Time.time);

        // ─────────────────────────────────────────────────────────────────
        //  SHAPE APPLICATION
        // ─────────────────────────────────────────────────────────────────

        public void ApplyShape()
        {
            switch (shape)
            {
                case TriggerShape.Box:
                {
                    var col       = EnsureCollider<BoxCollider>();
                    col.isTrigger = true;
                    col.center    = boxCenter;
                    col.size      = boxSize;
                    break;
                }
                case TriggerShape.Sphere:
                {
                    var col       = EnsureCollider<SphereCollider>();
                    col.isTrigger = true;
                    col.center    = sphereCenter;
                    col.radius    = sphereRadius;
                    break;
                }
                case TriggerShape.Capsule:
                {
                    var col       = EnsureCollider<CapsuleCollider>();
                    col.isTrigger = true;
                    col.center    = capsuleCenter;
                    col.radius    = capsuleRadius;
                    col.height    = capsuleHeight;
                    col.direction = (int)capsuleDirection;
                    break;
                }
                case TriggerShape.Cylinder:
                {
                    var col       = EnsureCollider<CapsuleCollider>();
                    col.isTrigger = true;
                    col.center    = cylinderCenter;
                    col.radius    = cylinderRadius;
                    col.height    = cylinderHeight;
                    col.direction = (int)cylinderDirection;
                    break;
                }
                case TriggerShape.Mesh:
                {
                    var col        = EnsureCollider<MeshCollider>();
                    // convex must be set BEFORE isTrigger — Unity requires it
                    col.convex     = true;
                    col.isTrigger  = true;
                    col.sharedMesh = meshTrigger;
                    break;
                }
            }
        }

        // Returns the correct collider type if it already exists as the sole collider.
        // Otherwise destroys ALL colliders on this object and adds a fresh one.
        private T EnsureCollider<T>() where T : Collider
        {
            var all = GetComponents<Collider>();

            // Already correct and clean
            if (all.Length == 1 && all[0] is T existing) return existing;

            // Destroy all (wrong type or stacked duplicates)
            foreach (var c in all)
                DestroyImmediate(c);

            return gameObject.AddComponent<T>();
        }

        // ─────────────────────────────────────────────────────────────────
        //  GIZMOS
        // ─────────────────────────────────────────────────────────────────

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

            Color baseColor = new Color(
                Mathf.Clamp01(gizmoColor.r * brightness),
                Mathf.Clamp01(gizmoColor.g * brightness),
                Mathf.Clamp01(gizmoColor.b * brightness),
                1f);

            Color fillColor = new Color(baseColor.r, baseColor.g, baseColor.b,
                gizmoFillAlpha * (selected ? Mathf.Min(gizmoSelectedBrightness, 1f) : 1f));
            Color wireColor = new Color(baseColor.r, baseColor.g, baseColor.b,
                Mathf.Clamp01(gizmoWireAlpha * brightness));

            switch (shape)
            {
                case TriggerShape.Box:
                    DrawBox(fillColor, wireColor);
                    break;

                case TriggerShape.Sphere:
                    DrawSphere(fillColor, wireColor);
                    break;

                case TriggerShape.Capsule:
                    DrawCapsule(capsuleCenter, capsuleRadius, capsuleHeight, capsuleDirection, fillColor, wireColor, false);
                    break;

                case TriggerShape.Cylinder:
                    DrawCylinder(cylinderCenter, cylinderRadius, cylinderHeight, cylinderDirection, fillColor, wireColor);
                    break;

                case TriggerShape.Mesh:
                    DrawMeshGizmo(fillColor, wireColor);
                    break;
            }

            Gizmos.matrix = Matrix4x4.identity;
        }

        // ── Box ──────────────────────────────────────────────────────────

        private void DrawBox(Color fill, Color wire)
        {
            Gizmos.matrix = Matrix4x4.TRS(
                transform.TransformPoint(boxCenter),
                transform.rotation,
                transform.lossyScale);

            if (gizmoDrawFill) { Gizmos.color = fill; Gizmos.DrawCube(Vector3.zero, boxSize); }
            if (gizmoDrawWire) { Gizmos.color = wire; Gizmos.DrawWireCube(Vector3.zero, boxSize); }
        }

        // ── Sphere ───────────────────────────────────────────────────────

        private void DrawSphere(Color fill, Color wire)
        {
            Gizmos.matrix = Matrix4x4.identity;
            Vector3 wpos  = transform.TransformPoint(sphereCenter);
            float   s     = Mathf.Max(transform.lossyScale.x, transform.lossyScale.y, transform.lossyScale.z);
            float   r     = sphereRadius * s;

            if (gizmoDrawFill) { Gizmos.color = fill; Gizmos.DrawSphere(wpos, r); }
            if (gizmoDrawWire) { Gizmos.color = wire; Gizmos.DrawWireSphere(wpos, r); }
        }

        // ── Capsule ──────────────────────────────────────────────────────

        private void DrawCapsule(Vector3 center, float radius, float height,
            CapsuleDir dir, Color fill, Color wire, bool isCylinder)
        {
            Gizmos.matrix = Matrix4x4.identity;

            float   s       = Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
            float   r       = radius * s;
            float   halfH   = Mathf.Max(height * 0.5f - radius, 0f) * transform.lossyScale.y;
            Vector3 wCenter = transform.TransformPoint(center);

            Vector3 axis = dir == CapsuleDir.X ? transform.right
                         : dir == CapsuleDir.Y ? transform.up
                         : transform.forward;

            Vector3 top = wCenter + axis * halfH;
            Vector3 bot = wCenter - axis * halfH;

            if (gizmoDrawWire)
            {
                Gizmos.color = wire;
                Gizmos.DrawWireSphere(top, r);
                Gizmos.DrawWireSphere(bot, r);
                // connecting lines
                Vector3[] perp = Perpendiculars(axis);
                foreach (var p in perp)
                {
                    Gizmos.DrawLine(top + p * r, bot + p * r);
                }
            }

            if (gizmoDrawFill)
            {
                Gizmos.color = fill;
                Gizmos.DrawSphere(top, r);
                Gizmos.DrawSphere(bot, r);
                // fill cylinder body with a cube approximation
                Vector3 bodySize = Vector3.one * r * 2f;
                // pick the body axis dimension
                bodySize = dir == CapsuleDir.X ? new Vector3(halfH * 2f, r * 2f, r * 2f)
                         : dir == CapsuleDir.Y ? new Vector3(r * 2f, halfH * 2f, r * 2f)
                         : new Vector3(r * 2f, r * 2f, halfH * 2f);
                Gizmos.DrawCube(wCenter, bodySize);
            }
        }

        // ── Cylinder ─────────────────────────────────────────────────────

        private void DrawCylinder(Vector3 center, float radius, float height,
            CapsuleDir dir, Color fill, Color wire)
        {
            Gizmos.matrix = Matrix4x4.identity;

            float   s       = Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
            float   r       = radius * s;
            float   halfH   = height * 0.5f * transform.lossyScale.y;
            Vector3 wCenter = transform.TransformPoint(center);

            Vector3 axis = dir == CapsuleDir.X ? transform.right
                         : dir == CapsuleDir.Y ? transform.up
                         : transform.forward;

            Vector3 top = wCenter + axis * halfH;
            Vector3 bot = wCenter - axis * halfH;

            if (gizmoDrawFill)
            {
                // approximate fill with cube
                Gizmos.color = fill;
                Vector3 bodySize = dir == CapsuleDir.X ? new Vector3(height, r * 2f, r * 2f)
                                 : dir == CapsuleDir.Y ? new Vector3(r * 2f, height, r * 2f)
                                 : new Vector3(r * 2f, r * 2f, height);
                Gizmos.DrawCube(wCenter, bodySize);
            }

            if (gizmoDrawWire)
            {
                Gizmos.color = wire;
                // top ring
                DrawWireCircle(top, axis, r, 24);
                // bottom ring
                DrawWireCircle(bot, axis, r, 24);
                // connecting lines
                Vector3[] perp = Perpendiculars(axis);
                foreach (var p in perp)
                    Gizmos.DrawLine(top + p * r, bot + p * r);
            }
        }

        // ── Mesh ─────────────────────────────────────────────────────────

        private void DrawMeshGizmo(Color fill, Color wire)
        {
            if (meshTrigger == null) return;

            Gizmos.matrix = Matrix4x4.TRS(
                transform.TransformPoint(meshCenter),
                transform.rotation,
                transform.lossyScale);

            if (gizmoDrawFill) { Gizmos.color = fill; Gizmos.DrawMesh(meshTrigger); }
            if (gizmoDrawWire) { Gizmos.color = wire; Gizmos.DrawWireMesh(meshTrigger); }
        }

        // ── Helpers ──────────────────────────────────────────────────────

        private void DrawWireCircle(Vector3 center, Vector3 normal, float radius, int segments)
        {
            Vector3 perp = Vector3.Cross(normal, Vector3.up);
            if (perp.sqrMagnitude < 0.001f) perp = Vector3.Cross(normal, Vector3.right);
            perp.Normalize();

            Vector3 prev = center + perp * radius;
            for (int i = 1; i <= segments; i++)
            {
                float   angle = (i / (float)segments) * Mathf.PI * 2f;
                Vector3 next  = center + (Quaternion.AngleAxis(angle * Mathf.Rad2Deg, normal) * perp) * radius;
                Gizmos.DrawLine(prev, next);
                prev = next;
            }
        }

        private static Vector3[] Perpendiculars(Vector3 axis)
        {
            Vector3 right   = Vector3.Cross(axis, Vector3.up);
            if (right.sqrMagnitude < 0.001f) right = Vector3.Cross(axis, Vector3.forward);
            right.Normalize();
            Vector3 forward = Vector3.Cross(axis, right).normalized;
            return new[] { right, -right, forward, -forward };
        }
#endif
    }
}
