using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// World-tracked screen-space icon.
///
/// The icon lives on a Screen Space - Overlay canvas but follows a world-space
/// anchor point exactly — no lag, no drift, no CanvasScaler issues.
///
/// How positioning works:
///   WorldToViewportPoint  →  0-1 range, camera-independent
///   Multiply by canvas rect size  →  canvas local units
///   Anchor (0.5, 0.5) + offset from centre  →  final anchoredPosition
///
/// Occlusion: Physics.Linecast camera → anchor. Icon hides if blocked or behind camera.
///
/// All original features preserved:
///   Zone / LookAt / Both trigger modes
///   Sphere / Box zone shapes
///   Show delay + fade
///   HideMode: Never / AfterInteract / OnZoneExit
///   SetInUse, SetVisible, SetSprite, ResetState, SuppressNextInteract
/// </summary>
public class WorldIconTrigger : MonoBehaviour
{
    // ─────────────────────────────────────────────────────────────────────
    // Inspector
    // ─────────────────────────────────────────────────────────────────────

    [Header("Icon")]
    [SerializeField] private Sprite icon;
    [Tooltip("Icon size in pixels.")]
    [SerializeField] private float iconSizePx = 48f;

    [Header("Position")]
    [Tooltip("World-space offset from this object's pivot where the icon appears.")]
    [SerializeField] private Vector3 worldOffset = new Vector3(0f, 0.3f, 0f);

    // ── Trigger mode ──────────────────────────────────────────────────────

    public enum TriggerMode  { Zone, LookAt, Both }
    public enum TriggerShape { Sphere, Box }

    [Header("Trigger Mode")]
    [SerializeField] private TriggerMode triggerMode = TriggerMode.Zone;

    [Header("Zone Settings")]
    [SerializeField] private TriggerShape triggerShape  = TriggerShape.Sphere;
    [SerializeField] private Vector3      triggerCenter = Vector3.zero;
    [Tooltip("Sphere: radius (x). Box: full size on each axis.")]
    [SerializeField] private Vector3      triggerSize   = new Vector3(2f, 2f, 2f);

    [Header("LookAt Settings")]
    [Tooltip("Auto-found via Player tag if blank.")]
    [SerializeField] private InteractionManager interactionManager;

    // ── Timing ────────────────────────────────────────────────────────────

    [Header("Timing")]
    [SerializeField] private float showDelay    = 0f;
    [SerializeField] private float fadeDuration = 0.2f;

    // ── Occlusion ─────────────────────────────────────────────────────────

    [Header("Occlusion")]
    [Tooltip("Layers that block the icon. Set to your Environment/Default layer. " +
             "Zero = occlusion disabled.")]
    [SerializeField] private LayerMask occlusionMask;
    [Tooltip("Nudge the linecast start toward the anchor so it does not self-occlude.")]
    [SerializeField] private float occlusionBias = 0.15f;

    // ── Hide behaviour ────────────────────────────────────────────────────

    public enum HideMode
    {
        [InspectorName("Never")]                          Never,
        [InspectorName("After N interacts (immediate)")] AfterInteract,
        [InspectorName("After N interacts (on exit)")]   OnZoneExit,
    }

    [Header("Hide Behaviour")]
    [SerializeField] private HideMode hideMode           = HideMode.AfterInteract;
    [SerializeField] private int      interactionsToHide = 1;

    // ── References ────────────────────────────────────────────────────────

    [Header("References")]
    [Tooltip("Your Screen Space - Overlay canvas.")]
    [SerializeField] private Canvas targetCanvas;

    // ─────────────────────────────────────────────────────────────────────
    // Private state
    // ─────────────────────────────────────────────────────────────────────

    private RectTransform _iconRect;
    private Image         _iconImage;
    private RectTransform _canvasRect;
    private Camera        _cam;

    private bool  _inZone;
    private bool  _isLooked;
    private bool  _inUse;
    private bool  _permanentlyHidden;
    private bool  _pendingHideOnExit;
    private bool  _suppressNextInteract;
    private int   _interactCount;

    private float _alpha;
    private float _targetAlpha;
    private float _showDelayTimer;
    private float _fadeDurationSafe;

    private bool  _occluded;

    private Vector2 _targetPos;

    // Occlusion throttle
    private int _occlusionFrame;

    [Header("Performance")]
    [Tooltip("Run the occlusion linecast every N frames. 1 = every frame, 3 = every 3rd frame.")]
    [SerializeField] private int occlusionCheckInterval = 3;

    private IInteractable _ownInteractable;

    // ─────────────────────────────────────────────────────────────────────
    // Lifecycle
    // ─────────────────────────────────────────────────────────────────────

    private void Awake()
    {
        _fadeDurationSafe = Mathf.Max(fadeDuration, 0.0001f);
        _ownInteractable  = GetComponent<IInteractable>();
        _cam              = Camera.main;

        // Spread occlusion linecasts across frames so all icons never fire on the same frame
        _occlusionFrame = Mathf.Abs(GetInstanceID()) % Mathf.Max(occlusionCheckInterval, 1);

        BuildZoneCollider();
        WireLookAt();
        BuildIcon();
    }

    private void OnDestroy()
    {
        if (interactionManager != null)
            interactionManager.OnFocusChanged -= OnFocusChanged;

        if (_iconImage != null)
            Destroy(_iconImage.gameObject);
    }

    private void LateUpdate()
    {
        if (_iconImage == null) return;
        if (_cam == null) { _cam = Camera.main; return; }

        // ── 1. Condition ──────────────────────────────────────────────────

        bool conditionMet = triggerMode switch
        {
            TriggerMode.Zone   => _inZone,
            TriggerMode.LookAt => _isLooked,
            _                  => _inZone || _isLooked,
        };

        bool couldShow = conditionMet && !_permanentlyHidden && !_inUse;

        // ── 2. Occlusion (throttled — runs every N frames only) ───────────

        if (couldShow)
        {
            // Only re-evaluate occlusion on designated frames
            // Uses a per-instance frame offset so all icons don't linecast the same frame
            if (Time.frameCount % occlusionCheckInterval == _occlusionFrame)
            {
                Vector3 anchor   = transform.position + worldOffset;
                Vector3 toAnchor = anchor - _cam.transform.position;

                if (Vector3.Dot(_cam.transform.forward, toAnchor) <= 0f)
                {
                    _occluded = true;
                }
                else if (occlusionMask != 0)
                {
                    Vector3 start = _cam.transform.position + toAnchor.normalized * occlusionBias;
                    _occluded = Physics.Linecast(start, anchor, occlusionMask,
                                                 QueryTriggerInteraction.Ignore);
                }
                else
                {
                    _occluded = false;
                }
            }
        }
        else
        {
            _occluded = false;
        }

        // ── 3. Target alpha ───────────────────────────────────────────────

        bool shouldShow = couldShow && !_occluded;

        if (shouldShow)
        {
            if (showDelay > 0f)
            {
                _showDelayTimer += Time.deltaTime;
                _targetAlpha = _showDelayTimer >= showDelay ? 1f : 0f;
            }
            else
            {
                _targetAlpha = 1f;
            }
        }
        else
        {
            _showDelayTimer = 0f;
            _targetAlpha    = 0f;
        }

        // ── 4. Fade ───────────────────────────────────────────────────────

        if (!Mathf.Approximately(_alpha, _targetAlpha))
        {
            _alpha = Mathf.MoveTowards(_alpha, _targetAlpha,
                                       Time.deltaTime / _fadeDurationSafe);
            ApplyAlpha(_alpha);
        }

        if (_alpha <= 0f) return;

        // Compute canvas target position
        Vector3 vp = _cam.WorldToViewportPoint(transform.position + worldOffset);
        Rect    cr = _canvasRect.rect;

        _targetPos = new Vector2(
            (vp.x - 0.5f) * cr.width,
            (vp.y - 0.5f) * cr.height);

        // ── 5. Position — smooth follow ───────────────────────────────────
        //
        // Target is already computed above (before the wasInvisible snap).
        // Lerp uses an exponential decay so speed feels consistent at any framerate.

        // Snap instantly to world anchor — no smoothing, no overshoot
        _iconRect.anchoredPosition = _targetPos;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Setup
    // ─────────────────────────────────────────────────────────────────────

    private void BuildIcon()
    {
        if (targetCanvas == null)
        {
#if UNITY_EDITOR
            Debug.LogError($"[WorldIconTrigger] targetCanvas not assigned on '{gameObject.name}'.");
#endif
            return;
        }

        _canvasRect = targetCanvas.GetComponent<RectTransform>();

        var go = new GameObject($"[Icon] {gameObject.name}");
        go.transform.SetParent(targetCanvas.transform, false);

        _iconRect            = go.AddComponent<RectTransform>();
        _iconRect.anchorMin  = new Vector2(0.5f, 0.5f);
        _iconRect.anchorMax  = new Vector2(0.5f, 0.5f);
        _iconRect.pivot      = new Vector2(0.5f, 0.5f);
        _iconRect.sizeDelta  = new Vector2(iconSizePx, iconSizePx);
        _iconRect.anchoredPosition = Vector2.zero;

        _iconImage               = go.AddComponent<Image>();
        _iconImage.sprite        = icon;
        _iconImage.raycastTarget = false;

        ApplyAlpha(0f);
    }

    private void BuildZoneCollider()
    {
        if (triggerMode != TriggerMode.Zone && triggerMode != TriggerMode.Both) return;

        var zoneGO = new GameObject("_ZoneTrigger");
        zoneGO.transform.SetParent(transform);
        zoneGO.transform.localPosition = Vector3.zero;
        zoneGO.transform.localRotation = Quaternion.identity;
        zoneGO.transform.localScale    = Vector3.one;
        zoneGO.AddComponent<ZoneTriggerForwarder>().Init(this);

        if (triggerShape == TriggerShape.Sphere)
        {
            var sc       = zoneGO.AddComponent<SphereCollider>();
            sc.isTrigger = true;
            sc.center    = triggerCenter;
            sc.radius    = triggerSize.x;
        }
        else
        {
            var bc       = zoneGO.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.center    = triggerCenter;
            bc.size      = triggerSize;
        }
    }

    private void WireLookAt()
    {
        if (triggerMode != TriggerMode.LookAt && triggerMode != TriggerMode.Both) return;

        if (interactionManager == null)
        {
            var p = GameObject.FindWithTag("Player");
            if (p != null) interactionManager = p.GetComponent<InteractionManager>();
        }

        if (interactionManager != null)
            interactionManager.OnFocusChanged += OnFocusChanged;
#if UNITY_EDITOR
        else
            Debug.LogWarning($"[WorldIconTrigger] No InteractionManager found on '{gameObject.name}'.");
#endif
    }

    // ─────────────────────────────────────────────────────────────────────
    // Trigger callbacks
    // ─────────────────────────────────────────────────────────────────────

    internal void OnZoneTriggerEnter(Collider other)
    {
        if (_permanentlyHidden || !other.CompareTag("Player")) return;
        _inZone         = true;
        _showDelayTimer = 0f;
    }

    internal void OnZoneTriggerExit(Collider other)
    {
        if (!other.CompareTag("Player")) return;
        _inZone = false;

        if (_pendingHideOnExit)
        {
            _pendingHideOnExit = false;
            _permanentlyHidden = true;
        }
    }

    private void OnFocusChanged(IInteractable focused)
    {
        _isLooked = focused != null && ReferenceEquals(focused, _ownInteractable);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Public API
    // ─────────────────────────────────────────────────────────────────────

    public void OnInteracted()
    {
        if (_suppressNextInteract) { _suppressNextInteract = false; return; }
        if (hideMode == HideMode.Never) return;

        _interactCount++;
        if (_interactCount < interactionsToHide) return;

        if (hideMode == HideMode.AfterInteract)
        {
            _permanentlyHidden = true;
            _targetAlpha       = 0f;
        }
        else
        {
            _pendingHideOnExit = true;
        }
    }

    public void SetInUse(bool inUse)    => _inUse = inUse;
    public void SuppressNextInteract()  => _suppressNextInteract = true;
    public void SetSprite(Sprite s)     { if (_iconImage != null) _iconImage.sprite = s; }

    public void SetVisible(bool visible)
    {
        _permanentlyHidden = !visible;
        if (!visible) _targetAlpha = 0f;
    }

    public void ResetState()
    {
        _permanentlyHidden    = false;
        _pendingHideOnExit    = false;
        _suppressNextInteract = false;
        _inUse                = false;
        _interactCount        = 0;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────────────────────────────

    private void ApplyAlpha(float a)
    {
        _alpha = a;
        if (_iconImage == null) return;
        var c = _iconImage.color;
        c.a   = a;
        _iconImage.color = c;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Editor gizmos
    // ─────────────────────────────────────────────────────────────────────

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (triggerMode == TriggerMode.Zone || triggerMode == TriggerMode.Both)
        {
            Vector3 centre = transform.position + transform.TransformDirection(triggerCenter);
            Gizmos.color   = new Color(1f, 1f, 0f, 0.12f);
            if (triggerShape == TriggerShape.Sphere)
            {
                Gizmos.DrawSphere(centre, triggerSize.x);
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(centre, triggerSize.x);
            }
            else
            {
                Gizmos.DrawCube(centre, triggerSize);
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireCube(centre, triggerSize);
            }
        }

        Vector3 iconPos = transform.position + worldOffset;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(iconPos, 0.05f);
        UnityEditor.Handles.color = new Color(0f, 1f, 1f, 0.4f);
        UnityEditor.Handles.DrawDottedLine(transform.position, iconPos, 3f);
    }
#endif
}

// ─────────────────────────────────────────────────────────────────────────────
// Zone forwarder
// ─────────────────────────────────────────────────────────────────────────────

internal class ZoneTriggerForwarder : MonoBehaviour
{
    private WorldIconTrigger _owner;
    internal void Init(WorldIconTrigger owner) => _owner = owner;
    private void OnTriggerEnter(Collider other) => _owner?.OnZoneTriggerEnter(other);
    private void OnTriggerExit(Collider other)  => _owner?.OnZoneTriggerExit(other);
}
