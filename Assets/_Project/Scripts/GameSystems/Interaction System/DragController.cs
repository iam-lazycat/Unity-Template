using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections.Generic;
using System;

/// <summary>
/// Amnesia-style physics dragging.
///
/// How it works:
///   • On pickup, we record the exact world-space hit point on the object's surface
///     and express it as a local offset from the Rigidbody's centre of mass.
///   • Every FixedUpdate we project a ray from the camera through the cursor and
///     find a target world position at the original pickup distance.
///   • We calculate the velocity the grab point NEEDS to reach that target this
///     frame, clamp it to a max speed, and set it via AddForceAtPosition — so the
///     object tilts, pivots, and wobbles naturally when grabbed off-centre.
///   • Light objects (≤ maxLevitateMass): gravity disabled, full 3D tracking.
///   • Heavy objects (> maxLevitateMass): gravity stays on, Y velocity is never
///     changed — they slide along the ground pulled only on XZ.
///
/// Flow:
///   WorldDraggable.OnInteract → StartDrag()
///   Left mouse held           → object tracks cursor grab-point to world target
///   Press Examine key         → transitions to ExamineController (if WorldExaminable present)
///   Release left mouse        → Drop()
/// </summary>
public class DragController : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Drag Feel")]
    [Tooltip("How quickly the grab point moves toward the cursor target. Lower = floatier/heavier feel.")]
    [SerializeField] private float trackingSpeed = 12f;

    [Tooltip("Maximum speed (m/s) the object can be yanked. Prevents teleporting through walls.")]
    [SerializeField] private float maxDragSpeed = 8f;

    [Tooltip("How aggressively angular velocity is zeroed while dragging. 0 = free spin.")]
    [SerializeField] private float angularDamping = 8f;

    [Tooltip("Extra drag applied to the Rigidbody while held (restores on drop).")]
    [SerializeField] private float heldLinearDrag = 6f;

    [Header("Mass Limits")]
    [Tooltip("Objects heavier than this cannot be picked up at all.")]
    [SerializeField] private float maxLiftMass = 30f;

    [Tooltip("Objects at or below this mass levitate freely. Heavier ones slide on the ground.")]
    [SerializeField] private float maxLevitateMass = 10f;

    [Header("Distance")]
    [Tooltip("Default hold distance if no raycast hit distance is available.")]
    [SerializeField] private float defaultHoldDistance = 2.2f;

    [Header("Layers")]
    [Tooltip("Layer applied to the held object while dragging. Create a 'Held' layer in Unity and assign it here. " +
             "Exclude it from your ground/player collision matrix so the player can't stand on held objects.")]
    [SerializeField] private LayerMask heldLayer;

    [Header("References (auto-found if blank)")]
    [SerializeField] private Camera            playerCamera;
    [SerializeField] private InteractionManager interactionManager;

    [Header("Input Actions")]
    [Tooltip("Action that triggers examine mode while dragging. Typically your 'Examine' action.")]
    [SerializeField] private InputActionReference examineAction;

    [Header("Drag GameObject Lists (only applied when dragged object also has WorldExaminable)")]
    [Tooltip("These GameObjects are SET ACTIVE when dragging begins.")]
    [SerializeField] private List<GameObject> dragEnableObjects = new List<GameObject>();

    [Tooltip("These GameObjects are SET INACTIVE when dragging begins.")]
    [SerializeField] private List<GameObject> dragDisableObjects = new List<GameObject>();

    // ── Events ────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when the player presses Examine while dragging an object that has WorldExaminable.
    /// Passes (objectToExamine). InteractionManager wires this to ExamineController.StartExamine.
    /// DragController itself has zero knowledge of ExamineController.
    /// </summary>
    public event Action<GameObject> OnWantsToExamine;

    // ── Public state ──────────────────────────────────────────────────────

    public bool IsDragging => _isDragging;
    public GameObject DraggedObject => _draggedObject;

    // ── Private state ─────────────────────────────────────────────────────

    private bool _isDragging;
    private GameObject _draggedObject;
    private Rigidbody _draggedRb;
    private WorldDraggable _draggedComponent;
    private WorldExaminable _draggedExaminable;

    // The local-space offset from the Rigidbody centre to where the player grabbed
    private Vector3 _localGrabOffset;

    // Distance from camera to the grab point at the moment of pickup
    private float _holdDistance;

    // Whether this object is being levitated (gravity off) or ground-dragged
    private bool _isLevitating;

    // Original Rigidbody values restored on drop
    private RigidbodyInterpolation _originalInterpolation;
    private float _originalLinearDrag;
    private bool _originalUseGravity;

    // Original layer — restored on drop so the object returns to its proper layer
    private int _originalLayer;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>();
        if (interactionManager == null) interactionManager = GetComponent<InteractionManager>();

        if (examineAction != null)
            examineAction.action.performed += _ => TryTransitionToExamine();
    }

    private void Update()
    {
        if (!_isDragging) return;

        // Drop on release or right-click
        if (!Mouse.current.leftButton.isPressed || Mouse.current.rightButton.wasPressedThisFrame)
            Drop();
    }

    private void FixedUpdate()
    {
        if (!_isDragging || _draggedRb == null) return;

        // ── 1. Find the target world position for the grab point ──────────

        Ray ray = playerCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        Vector3 target = ray.GetPoint(_holdDistance);

        // Apply height offset from WorldDraggable (levitation only)
        if (_isLevitating && _draggedComponent != null)
            target.y += _draggedComponent.HeightOffset;

        // ── 2. Find where the grab point currently is in world space ──────

        Vector3 grabPointWorld = _draggedRb.position +
                                 _draggedRb.rotation * _localGrabOffset;

        // ── 3. Compute required velocity to move grab point to target ─────

        Vector3 delta = target - grabPointWorld;
        Vector3 requiredVel = delta * trackingSpeed;

        if (_isLevitating)
        {
            if (requiredVel.sqrMagnitude > maxDragSpeed * maxDragSpeed)
                requiredVel = requiredVel.normalized * maxDragSpeed;
        }
        else
        {
            // Ground drag — only XZ, let gravity handle Y
            requiredVel.y = 0f;
            Vector2 xz = new Vector2(requiredVel.x, requiredVel.z);
            if (xz.magnitude > maxDragSpeed)
            {
                xz = xz.normalized * maxDragSpeed;
                requiredVel.x = xz.x;
                requiredVel.z = xz.y;
            }
        }

        // ── 4. Apply as a force at the grab point ─────────────────────────

        Vector3 velocityError = requiredVel - _draggedRb.linearVelocity;

        if (!_isLevitating)
            velocityError.y = 0f;

        _draggedRb.AddForceAtPosition(velocityError, grabPointWorld, ForceMode.VelocityChange);

        // ── 5. Dampen angular velocity ────────────────────────────────────

        _draggedRb.angularVelocity = Vector3.Lerp(
            _draggedRb.angularVelocity,
            Vector3.zero,
            Time.fixedDeltaTime * angularDamping);
    }

    // ── Public API ────────────────────────────────────────────────────────

    public void StartDrag(GameObject target, float pickupDistance, Vector3 hitPoint = default,
                          bool cameFromExamine = false)
    {
        if (_isDragging) return;

        var rb = target.GetComponent<Rigidbody>();
        if (rb == null) return;

        if (rb.mass > maxLiftMass) return;

        _draggedObject = target;
        _draggedRb = rb;
        _draggedComponent = target.GetComponent<WorldDraggable>();
        _draggedExaminable = target.GetComponent<WorldExaminable>();
        _isLevitating = rb.mass <= maxLevitateMass;

        _holdDistance = pickupDistance > 0f ? pickupDistance : defaultHoldDistance;

        if (hitPoint != default)
            _localGrabOffset = Quaternion.Inverse(rb.rotation) * (hitPoint - rb.position);
        else
            _localGrabOffset = Vector3.zero;

        _originalInterpolation = rb.interpolation;
        _originalLinearDrag = rb.linearDamping;
        _originalUseGravity = cameFromExamine ? true : rb.useGravity;

        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.linearDamping = heldLinearDrag;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        if (_isLevitating)
            rb.useGravity = false;

        // ── Layer swap ────────────────────────────────────────────────────
        // Move to heldLayer while dragging so it's excluded from the ground/player
        // collision matrix, preventing the player from standing on held objects.
        // Restored to original layer in Drop().
        _originalLayer = target.layer;
        SetLayerRecursive(target, (int)Mathf.Log(heldLayer.value, 2));

        interactionManager.IsLocked = true;

        (target.GetComponent<WorldIconTrigger>() ?? target.GetComponentInParent<WorldIconTrigger>())?.SetInUse(true);

        _isDragging = true;

        ApplyDragLists(true);
    }

    /// <summary>Called by ExamineController when the player returns to drag from examine mode.</summary>
    public void StartDragFromExamine(GameObject target)
        => StartDrag(target, defaultHoldDistance, Vector3.zero, cameFromExamine: true);

    /// <summary>Legacy overload — no hit point, grabs by centre.</summary>
    public void StartDrag(GameObject target, float pickupDistance = -1f)
        => StartDrag(target, pickupDistance, Vector3.zero);

    public void Drop()
    {
        if (!_isDragging) return;

        if (_draggedRb != null)
        {
            _draggedRb.useGravity = _originalUseGravity;
            _draggedRb.interpolation = _originalInterpolation;
            _draggedRb.linearDamping = _originalLinearDrag;
        }

        // ── Restore layer ─────────────────────────────────────────────────
        if (_draggedObject != null)
            SetLayerRecursive(_draggedObject, _originalLayer);

        interactionManager.IsLocked = false;
        interactionManager.ForceRefresh();
        if (_draggedObject != null)
            (_draggedObject.GetComponent<WorldIconTrigger>() ?? _draggedObject.GetComponentInParent<WorldIconTrigger>())?.SetInUse(false);

        ApplyDragLists(false);

        _draggedComponent?.OnDropped();

        _draggedObject = null;
        _draggedRb = null;
        _draggedComponent = null;
        _draggedExaminable = null;
        _isDragging = false;
    }

    /// <summary>Adjust hold distance at runtime (e.g. mouse-wheel push/pull).</summary>
    public void SetDragDistance(float distance)
    {
        _holdDistance = Mathf.Max(0.3f, distance);
    }

    // ── Private ───────────────────────────────────────────────────────────

    // ── Drag list helpers ─────────────────────────────────────────────────

    /// <summary>
    /// Activates/deactivates the drag lists — only when the dragged object
    /// also has a WorldExaminable component.
    /// </summary>
    private void ApplyDragLists(bool dragging)
    {
        if (_draggedExaminable == null) return;

        foreach (var go in dragEnableObjects)
            if (go != null) go.SetActive(dragging);

        foreach (var go in dragDisableObjects)
            if (go != null) go.SetActive(!dragging);
    }

    /// <summary>Sets the layer on a GameObject and all its children recursively.</summary>
    private void SetLayerRecursive(GameObject obj, int layer)
    {
        obj.layer = layer;
        foreach (Transform child in obj.transform)
            SetLayerRecursive(child.gameObject, layer);
    }

    private void TryTransitionToExamine()
    {
        if (!_isDragging || _draggedObject == null) return;
        if (_draggedExaminable == null) return;

        var objectToExamine = _draggedObject;

        if (_draggedRb != null)
        {
            _draggedRb.linearVelocity = Vector3.zero;
            _draggedRb.angularVelocity = Vector3.zero;
            _draggedRb.interpolation = _originalInterpolation;
            _draggedRb.linearDamping = _originalLinearDrag;
            // Leave gravity off — ExamineController owns it now
        }

        // Restore layer before handing off to ExamineController
        SetLayerRecursive(objectToExamine, _originalLayer);

        ApplyDragLists(false);

        _draggedObject = null;
        _draggedRb = null;
        _draggedComponent = null;
        _draggedExaminable = null;
        _isDragging = false;

        OnWantsToExamine?.Invoke(objectToExamine);
    }
}
