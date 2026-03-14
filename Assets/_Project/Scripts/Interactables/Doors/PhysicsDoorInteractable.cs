using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Horror-style physics door — camera locks on grab, mouse maps 1:1 to door angle.
/// Direction is calculated from the player's position so it always feels correct
/// regardless of which side you approach from.
///
/// Lock system:
///   Call SetLocked(true/false) from your key/inventory system when ready.
///   When locked, the player can grab the handle but the door immediately
///   resists and releases — classic "it won't budge" horror feel.
///
/// Multiplayer-ready architecture:
///   All syncable state lives in _state (DoorState struct).
///   To go multiplayer: inherit NetworkBehaviour, make _state a NetworkVariable,
///   change RequestStateChange() to a ServerRpc. No other changes needed.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(Animator))]
public class PhysicsDoorInteractable : MonoBehaviour, IInteractable
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Lock")]
    [SerializeField] private bool startsLocked = false;

    [Header("Swing Limits")]
    [SerializeField] private float minAngle =   0f;
    [SerializeField] private float maxAngle = 100f;

    [Header("Feel")]
    [Tooltip("Degrees of door movement per pixel of mouse movement. Lower = heavier door.")]
    [SerializeField] private float degreesPerPixel = 0.5f;

    [Tooltip("How fast the door angle smooths to target. Higher = snappier.")]
    [SerializeField] private float smoothing = 20f;

    [Header("Lock Feedback")]
    [Tooltip("Trigger parameter fired when player grabs a locked door. Leave blank to skip.")]
    [SerializeField] private string lockedTrigger = "Locked";

    [Tooltip("How long (seconds) to hold the grabbed-but-locked state before auto-releasing.")]
    [SerializeField] private float lockedReleaseDelay = 0.4f;

    // ── Syncable state ────────────────────────────────────────────────────
    //
    // MULTIPLAYER NOTE:
    //   Replace this with:  private NetworkVariable<DoorState> _netState = new();
    //   Then read via:       _netState.Value
    //   And write via:       RequestStateChange(newState)  →  ServerRpc  →  _netState.Value = s
    //
    private DoorState _state = DoorState.Default;

    // ── Local-only (never needs syncing) ──────────────────────────────────

    private float              _targetAngle;           // where mouse is dragging to
    private float              _dragSign;              // approach side (+1 / -1)
    private bool               _grabbedWhileLocked;    // this grab is resisting
    private float              _lockedReleaseTimer;

    private Rigidbody          _rb;
    private Animator           _animator;
    private WorldIconTrigger   _worldIcon;
    private Camera             _playerCamera;
    private FirstPersonCamera  _fpsCamera;
    private InteractionManager _interactionManager;

    // ── Public API ────────────────────────────────────────────────────────

    public bool IsLocked  => _state.isLocked;
    public bool IsGrabbed => _state.isGrabbed;

    /// <summary>
    /// Lock or unlock the door.
    ///   door.SetLocked(false); // player used the correct key
    /// </summary>
    public void SetLocked(bool locked)
    {
        var next = _state;
        next.isLocked = locked;
        RequestStateChange(next);
    }

#if UNITY_EDITOR
    [ContextMenu("Lock Door")]
    private void DebugLock()   => SetLocked(true);

    [ContextMenu("Unlock Door")]
    private void DebugUnlock() => SetLocked(false);
#endif

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt => "";

    public bool CanInteract(InteractionContext ctx) => !_state.isGrabbed;

    public void OnInteract(InteractionContext ctx)
    {
        if (_state.isGrabbed) return;

        _worldIcon?.SuppressNextInteract();
        _worldIcon?.SetInUse(true);

        _playerCamera       = ctx.PlayerCamera;
        _fpsCamera          = ctx.Player.GetComponent<FirstPersonCamera>();
        _interactionManager = ctx.Manager;

        Vector3 toPlayer = (ctx.Player.transform.position - transform.position).normalized;
        _dragSign = Mathf.Sign(Vector3.Dot(toPlayer, transform.right));

        _fpsCamera?.SetCameraEnabled(false);
        _interactionManager.IsLocked = true;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible   = false;

        _targetAngle = _state.angle;

        // MULTIPLAYER NOTE:
        //   Pass ctx.Player's NetworkObjectId as grabberID so other clients know who is grabbing.
        //   var next = _state; next.isGrabbed = true; next.grabberID = ctx.Player.NetworkObjectId;
        var next = _state;
        next.isGrabbed = true;
        next.grabberID = 0; // local player ID placeholder — replace with real ID in multiplayer
        RequestStateChange(next);

        if (_state.isLocked)
        {
            OnLockedInteract();
            _grabbedWhileLocked = true;
            _lockedReleaseTimer = lockedReleaseDelay;
        }
        else
        {
            _grabbedWhileLocked = false;
        }
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    // ── Overridable behaviour ─────────────────────────────────────────────

    protected virtual void OnLockedInteract()
    {
        if (!string.IsNullOrEmpty(lockedTrigger))
            _animator.SetTrigger(lockedTrigger);
    }

    // ── State machine ─────────────────────────────────────────────────────

    /// <summary>
    /// The single entry point for all state changes.
    ///
    /// Singleplayer: applies immediately.
    /// Multiplayer migration: turn this into a ServerRpc.
    ///   [ServerRpc] private void RequestStateChange(DoorState next) => _netState.Value = next;
    ///   Then subscribe: _netState.OnValueChanged += (_, s) => ApplyState(s);
    /// </summary>
    private void RequestStateChange(DoorState next)
    {
        // MULTIPLAYER: replace body with ServerRpc call
        ApplyState(next);
    }

    /// <summary>
    /// Applies a new DoorState. The only place _state is written and visuals are driven.
    /// In multiplayer, called by NetworkVariable.OnValueChanged on every client.
    /// </summary>
    private void ApplyState(DoorState next)
    {
        _state = next;
        _worldIcon?.SetVisible(_state.isLocked);
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _rb             = GetComponent<Rigidbody>();
        _animator       = GetComponent<Animator>();
        _worldIcon      = GetComponent<WorldIconTrigger>();
        _rb.isKinematic = true;
        _rb.useGravity  = false;

        _state = startsLocked ? DoorState.Locked : DoorState.Default;
        _worldIcon?.SetVisible(_state.isLocked);
    }

    private void Update()
    {
        if (!_state.isGrabbed) return;

        // ── Locked grab: count down then auto-release ─────────────────────

        if (_grabbedWhileLocked)
        {
            _lockedReleaseTimer -= Time.deltaTime;
            if (_lockedReleaseTimer <= 0f || !Mouse.current.leftButton.isPressed)
                Release();
            return;
        }

        // ── Normal grab: release on LMB up ────────────────────────────────

        if (!Mouse.current.leftButton.isPressed)
        {
            Release();
            return;
        }

        // ── Mouse → target angle ──────────────────────────────────────────

        Vector2 mouseDelta  = Mouse.current.delta.ReadValue();
        Vector3 mouseWorld  = _playerCamera.transform.right * mouseDelta.x
                            + _playerCamera.transform.up    * mouseDelta.y;
        float   projected   = Vector3.Dot(mouseWorld, transform.forward);

        _targetAngle = Mathf.Clamp(
            _targetAngle + projected * degreesPerPixel * _dragSign,
            minAngle, maxAngle);
    }

    private void FixedUpdate()
    {
        if (!_state.isGrabbed && Mathf.Approximately(_state.angle, _targetAngle)) return;

        // Smooth current angle toward target
        float newAngle = Mathf.Lerp(_state.angle, _targetAngle, Time.fixedDeltaTime * smoothing);

        // Write angle back through RequestStateChange so it's always in _state
        // (cheap every FixedUpdate — no allocations, just a struct copy)
        var next = _state;
        next.angle = newAngle;
        RequestStateChange(next);

        // Apply to Rigidbody
        Quaternion localRot = Quaternion.Euler(0f, _state.angle, 0f);
        Quaternion worldRot = transform.parent != null
            ? transform.parent.rotation * localRot
            : localRot;

        _rb.MoveRotation(worldRot);
    }

    // ── Private ───────────────────────────────────────────────────────────

    private void Release()
    {
        _grabbedWhileLocked = false;
        _worldIcon?.SetInUse(false);

        _fpsCamera?.SetCameraEnabled(true);

        if (_interactionManager != null)
        {
            _interactionManager.IsLocked = false;
            _interactionManager.ForceRefresh();
        }

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible   = false;

        _playerCamera       = null;
        _fpsCamera          = null;
        _interactionManager = null;

        var next = _state;
        next.isGrabbed = false;
        next.grabberID = -1;
        RequestStateChange(next);
    }

    // ── Gizmos ────────────────────────────────────────────────────────────

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(transform.position, 0.06f);

        Vector3 minDir = Quaternion.Euler(0, minAngle, 0) * transform.forward;
        Vector3 maxDir = Quaternion.Euler(0, maxAngle, 0) * transform.forward;

        Gizmos.color = Color.green;
        Gizmos.DrawLine(transform.position, transform.position + minDir * 0.8f);

        Gizmos.color = new Color(1f, 0.4f, 0f);
        Gizmos.DrawLine(transform.position, transform.position + maxDir * 0.8f);

        if (_state.isLocked)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.position, 0.12f);
        }
    }
#endif
}
