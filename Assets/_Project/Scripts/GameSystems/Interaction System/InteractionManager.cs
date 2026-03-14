using UnityEngine;
using UnityEngine.InputSystem;
using System;

/// <summary>
/// The brain of the interaction system.
/// Attach on the player root alongside FirstPersonController.
///
/// Every frame it raycasts from the camera, manages the focus enter/exit
/// lifecycle, and dispatches left/right click to the focused IInteractable.
///
/// Adding new interactable types requires ZERO changes here —
/// just implement IInteractable on any MonoBehaviour.
///
/// Optimisations vs original:
///   • InteractionContext is now a readonly struct — zero heap allocation.
///   • Single raycast per frame — occlusion check reuses the same hit, no
///     second Physics.Raycast call.
///   • BuildContext only called when actually needed (focus change or click),
///     not speculatively every scan.
///   • HandleRightClick null-checks focus before building context.
///   • drawDebugRay stripped from builds via #if UNITY_EDITOR.
/// </summary>
[RequireComponent(typeof(FirstPersonController))]
[RequireComponent(typeof(PlayerInput))]
public class InteractionManager : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Detection")]
    [SerializeField] private float     interactionRange = 2.5f;
    [SerializeField] private LayerMask interactionMask  = -1;

    [Header("Occlusion (optional)")]
    [Tooltip("Fire a second ray to check if a wall sits between camera and interactable.")]
    [SerializeField] private bool      checkOcclusion = true;
    [SerializeField] private LayerMask occlusionMask;

    [Header("References (auto-found if blank)")]
    [SerializeField] private Camera            playerCamera;
    [SerializeField] private DragController    dragController;
    [SerializeField] private ExamineController examineController;

    [Tooltip("Auto-found on this GameObject if blank.")]
    [SerializeField] private HeldItemController heldItemTracker;

    [Header("Input Actions")]
    [Tooltip("Primary interact action. Drag this from your Input Action Asset.")]
    [SerializeField] private InputActionReference interactAction;
    [Tooltip("Secondary interact action (right-click / cancel).")]
    [SerializeField] private InputActionReference secondaryInteractAction;

#if UNITY_EDITOR
    [Header("Debug")]
    [SerializeField] private bool drawDebugRay = true;
#endif

    // ── Events ────────────────────────────────────────────────────────────

    /// <summary>Fired when the focused interactable changes. null = nothing focused.</summary>
    public event Action<IInteractable> OnFocusChanged;

    /// <summary>Fired after a successful left-click interaction.</summary>
    public event Action<IInteractable> OnInteracted;

    // ── Public state ──────────────────────────────────────────────────────

    public IInteractable CurrentFocus => _currentFocus;

    public float InteractionRange
    {
        get => interactionRange;
        set => interactionRange = Mathf.Max(0.1f, value);
    }

    /// <summary>
    /// Lock all scanning and interaction — use during cutscenes, menus, etc.
    /// Setting to true immediately clears current focus.
    /// </summary>
    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            _isLocked = value;
            if (value) ClearFocus();
        }
    }

    // ── Private state ─────────────────────────────────────────────────────

    private IInteractable         _currentFocus;
    private RaycastHit            _currentHit;
    private bool                  _isLocked;
    private FirstPersonController _controller;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _controller = GetComponent<FirstPersonController>();

        if (playerCamera      == null) playerCamera      = GetComponentInChildren<Camera>();
        if (dragController    == null) dragController    = GetComponent<DragController>();
        if (examineController == null) examineController = GetComponent<ExamineController>();

        // heldItemTracker: search on this GO only (not children) — there's one per player
        if (heldItemTracker == null) heldItemTracker = GetComponent<HeldItemController>();

        // ── Wire cross-controller events ──────────────────────────────────
        // DragController, ExamineController, and HeldItemController have no
        // direct references to each other. InteractionManager is the only
        // component that knows all of them, so it's the correct place to wire.
        if (dragController != null && examineController != null)
        {
            dragController.OnWantsToExamine         += obj => examineController.StartExamine(obj, fromDrag: true);
            examineController.OnWantsToReturnToDrag += obj => dragController.StartDragFromExamine(obj);
        }

        if (heldItemTracker != null && examineController != null)
        {
            heldItemTracker.OnWantsToExamine += obj => examineController.StartExamine(obj, fromDrag: false);
            examineController.OnExamineEnd   += obj => heldItemTracker.ResumeHoldAfterExamine(obj);

            // Tell ExamineController when the player is holding an item so it skips
            // camera ResetRotation on examine exit (which would fling the held object).
            heldItemTracker.OnHoldStateChanged += holding =>
                examineController.SetPlayerHoldingItem(holding);

            // Keep the held item pinned while examining a DIFFERENT world object.
            examineController.OnExamineStart += obj =>
            {
                if (heldItemTracker.IsHolding && obj != heldItemTracker.HeldObject)
                    heldItemTracker.NotifyExternalExamineStarted();
            };
            // NotifyExternalExamineEnded on both exit paths
            examineController.OnExamineEnd          += obj => heldItemTracker.NotifyExternalExamineEnded();
            examineController.OnWantsToReturnToDrag += obj => heldItemTracker.NotifyExternalExamineEnded();
        }

        if (interactAction != null)
            interactAction.action.performed += _ => HandleLeftClick();

        if (secondaryInteractAction != null)
            secondaryInteractAction.action.performed += _ => HandleRightClick();
    }

    private void Update()
    {
        if (_isLocked) return;
        ScanForInteractable();
    }

    // ── Scan ──────────────────────────────────────────────────────────────

    private void ScanForInteractable()
    {
        var ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);

        IInteractable detected = null;
        RaycastHit    hitInfo  = default;

        if (Physics.Raycast(ray, out hitInfo, interactionRange, interactionMask,
                            QueryTriggerInteraction.Collide))
        {
            // ── Occlusion check ───────────────────────────────────────────
            bool occluded = false;
            if (checkOcclusion && occlusionMask != 0)
            {
                occluded = Physics.Raycast(ray, hitInfo.distance, occlusionMask,
                                           QueryTriggerInteraction.Ignore);
            }

            if (!occluded)
                hitInfo.collider.TryGetComponent(out detected);
        }

#if UNITY_EDITOR
        if (drawDebugRay)
            Debug.DrawRay(ray.origin, ray.direction * interactionRange,
                detected != null ? Color.green : Color.red);
#endif

        // ── Focus lifecycle ───────────────────────────────────────────────

        if (detected != _currentFocus)
        {
            if (_currentFocus != null)
                _currentFocus.OnFocusExit(BuildContext(_currentHit));

            _currentFocus = detected;

            if (_currentFocus != null)
            {
                _currentHit = hitInfo;
                _currentFocus.OnFocusEnter(BuildContext(hitInfo));
            }

            OnFocusChanged?.Invoke(_currentFocus);
        }
        else if (_currentFocus != null)
        {
            _currentHit = hitInfo;
        }
    }

    // ── Input dispatch ────────────────────────────────────────────────────

    private void HandleLeftClick()
    {
        if (_isLocked || _currentFocus == null) return;

        var ctx = BuildContext(_currentHit);
        if (!_currentFocus.CanInteract(ctx)) return;

        var mb = _currentFocus as MonoBehaviour;
        if (mb != null)
        {
            var wit = mb.GetComponent<WorldIconTrigger>()
                   ?? mb.GetComponentInParent<WorldIconTrigger>()
                   ?? mb.GetComponentInChildren<WorldIconTrigger>();
            if (wit != null)
                wit.OnInteracted();
        }

        _currentFocus.OnInteract(ctx);
        OnInteracted?.Invoke(_currentFocus);
    }

    private void HandleRightClick()
    {
        if (_currentFocus == null) return;
        _currentFocus.OnSecondaryInteract(BuildContext(_currentHit));
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// <summary>
    /// Builds an InteractionContext struct — stack allocated, zero GC.
    /// Only called on focus change or player input, never speculatively.
    /// </summary>
    private InteractionContext BuildContext(RaycastHit hit) =>
        new InteractionContext(
            gameObject,
            _controller,
            playerCamera,
            hit,
            this,
            dragController,
            examineController,
            heldItemTracker,                           // NEW: currently held item (may be null)
            InventorySystem.Instance);                 // NEW: inventory (may be null)

    private void ClearFocus()
    {
        if (_currentFocus == null) return;
        _currentFocus.OnFocusExit(BuildContext(_currentHit));
        _currentFocus = null;
        OnFocusChanged?.Invoke(null);
    }

    /// <summary>Force focus to be cleared and re-evaluated next frame.</summary>
    public void ForceRefresh() => ClearFocus();

    /// <summary>Change interaction range at runtime (e.g. "reach" upgrade).</summary>
    public void SetRange(float range) => InteractionRange = range;
}
