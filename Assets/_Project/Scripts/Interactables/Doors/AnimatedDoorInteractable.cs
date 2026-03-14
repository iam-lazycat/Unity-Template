using UnityEngine;
using System.Collections;

/// <summary>
/// Code-driven door. Opens/closes on left-click by lerping from the current
/// rotation to the target — closing a half-open door animates correctly
/// from wherever it actually is, with no snapping to 0,0,0.
///
/// Lock system:
///   • lockOnlyWhenClosed — if ticked, SetLocked(true) is ignored while the
///     door is open or mid-animation. Untick for doors that can be locked
///     regardless of their state (e.g. a deadbolt you flip at any point).
///   • The lock icon only shows when locked (and closed, if lockOnlyWhenClosed).
///   • Call SetLocked(false) from your key/inventory system to unlock.
///
/// Multiplayer-ready architecture:
///   All syncable state lives in _state (DoorState struct).
///   To go multiplayer: inherit NetworkBehaviour, make _state a NetworkVariable,
///   change RequestStateChange() to a ServerRpc. No other changes needed.
///
/// The Animator is kept ONLY for the locked rattle trigger.
/// All open/close movement is handled in code via Slerp coroutine.
///
/// Setup:
///   • Set openRotation to the local Euler angles of the fully open door.
///   • closedRotation defaults to 0,0,0 — change if your door's closed
///     position isn't the default local rotation.
///   • animSpeed controls travel speed — higher = snappier.
/// </summary>
[RequireComponent(typeof(Animator))]
public class AnimatedDoorInteractable : MonoBehaviour, IInteractable
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Rotation Targets")]
    [Tooltip("Local Euler angles when the door is fully open. e.g. (0, 90, 0)")]
    [SerializeField] private Vector3 openRotation   = new Vector3(0f, 90f, 0f);

    [Tooltip("Local Euler angles when the door is fully closed. Usually (0, 0, 0).")]
    [SerializeField] private Vector3 closedRotation = Vector3.zero;

    [Tooltip("How fast the door travels. Higher = snappier. Lower = heavier feel.")]
    [SerializeField] private float animSpeed = 3f;

    [Header("Lock")]
    [Tooltip("Door starts locked. Only takes effect if the door also starts closed.")]
    [SerializeField] private bool startsLocked = false;

    [Tooltip("If ticked, the door can only be locked when it is fully closed.\n" +
             "Untick for doors that can be locked at any angle (e.g. a deadbolt).")]
    [SerializeField] private bool lockOnlyWhenClosed = true;

    [Header("Animator Parameters (Rattle only)")]
    [Tooltip("Trigger fired when the player tries a locked door. Leave blank to skip.")]
    [SerializeField] private string lockedTrigger = "Locked";

    // ── Syncable state ────────────────────────────────────────────────────
    //
    // MULTIPLAYER NOTE:
    //   Replace this with:  private NetworkVariable<DoorState> _netState = new();
    //   Then read via:       _netState.Value
    //   And write via:       RequestStateChange(newState)  →  ServerRpc  →  _netState.Value = s
    //
    private DoorState _state = DoorState.Default;

    // ── Local-only (never needs syncing) ──────────────────────────────────

    private Animator         _animator;
    private WorldIconTrigger _worldIcon;
    private Quaternion       _openRot;
    private Quaternion       _closedRot;
    private bool             _isAnimating;   // visual only — not synced (each client runs its own tween)

    // ── Public API ────────────────────────────────────────────────────────

    public bool IsOpen      => _state.isOpen;
    public bool IsLocked    => _state.isLocked;
    public bool IsAnimating => _isAnimating;

    /// <summary>Lock the door. Ignored while open or animating if lockOnlyWhenClosed is ticked.</summary>
    public bool Lock() => SetLocked(true);

    /// <summary>Unlock the door. Always succeeds.</summary>
    public void Unlock() => SetLocked(false);

    /// <summary>Toggle open/closed from code — cutscenes, triggers, etc.</summary>
    public void Toggle()
    {
        if (_state.isLocked || _isAnimating) return;

        var next = _state;
        next.isOpen = !next.isOpen;
        RequestStateChange(next);
    }

    /// <summary>Animate to closed then lock. If already closed, just locks immediately.</summary>
    public void CloseAndLock() => StartCoroutine(CloseAndLockRoutine());

    /// <summary>
    /// Lock or unlock the door.
    /// If lockOnlyWhenClosed is ticked, locking is ignored while open or animating.
    /// Returns true if the lock state actually changed.
    /// </summary>
    public bool SetLocked(bool locked)
    {
        if (locked && lockOnlyWhenClosed && (_state.isOpen || _isAnimating))
        {
#if UNITY_EDITOR
            Debug.LogWarning($"[AnimatedDoorInteractable] Cannot lock '{gameObject.name}' " +
                             "while it is open or animating. Close it first, or untick lockOnlyWhenClosed.");
#endif
            return false;
        }

        var next = _state;
        next.isLocked = locked;
        RequestStateChange(next);
        return true;
    }

#if UNITY_EDITOR
    [ContextMenu("Lock Door")]
    private void DebugLock() => Lock();

    [ContextMenu("Unlock Door")]
    private void DebugUnlock() => Unlock();

    [ContextMenu("Toggle Door")]
    private void DebugToggle() { if (Application.isPlaying) Toggle(); }

    [ContextMenu("Close And Lock")]
    private void DebugCloseAndLock() { if (Application.isPlaying) CloseAndLock(); }
#endif

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt => "";

    public bool CanInteract(InteractionContext ctx) => !_isAnimating;

    public void OnInteract(InteractionContext ctx)
    {
        if (_isAnimating) return;

        if (_state.isLocked)
        {
            OnLockedInteract();
            return;
        }

        _worldIcon?.SuppressNextInteract();

        var next = _state;
        next.isOpen = !next.isOpen;
        RequestStateChange(next);
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    // ── Overridable behaviour ─────────────────────────────────────────────

    protected virtual void OnLockedInteract()
    {
        if (string.IsNullOrEmpty(lockedTrigger)) return;
        _animator.ResetTrigger(lockedTrigger);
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
    /// Applies a new DoorState. This is the only place _state is written and
    /// the only place visuals (transform, icon) are driven from state.
    ///
    /// In multiplayer this gets called by NetworkVariable.OnValueChanged on every client.
    /// </summary>
    private void ApplyState(DoorState next)
    {
        bool lockChanged = next.isLocked != _state.isLocked;
        bool openChanged = next.isOpen   != _state.isOpen;

        _state = next;

        // Update lock icon
        bool showIcon = lockOnlyWhenClosed ? (_state.isLocked && !_state.isOpen) : _state.isLocked;
        _worldIcon?.SetVisible(showIcon);

        // Trigger open/close animation if open state changed
        if (openChanged)
        {
            Quaternion target = _state.isOpen ? _openRot : _closedRot;
            StartCoroutine(AnimateDoor(transform.localRotation, target));
        }
    }

    // ── Animation coroutines ──────────────────────────────────────────────

    private IEnumerator CloseAndLockRoutine()
    {
        while (_isAnimating) yield return null;

        if (_state.isOpen)
        {
            var closeState = _state;
            closeState.isOpen = false;
            RequestStateChange(closeState);

            // Wait for the animation ApplyState triggered to complete
            while (_isAnimating) yield return null;
        }

        var lockState = _state;
        lockState.isLocked = true;
        RequestStateChange(lockState);
    }

    private IEnumerator AnimateDoor(Quaternion from, Quaternion to)
    {
        _isAnimating = true;

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * animSpeed;
            float smooth = Mathf.SmoothStep(0f, 1f, t);
            transform.localRotation = Quaternion.Slerp(from, to, smooth);
            yield return null;
        }

        transform.localRotation = to;
        _isAnimating = false;

        if (!_state.isOpen && lockOnlyWhenClosed)
            _worldIcon?.SetVisible(_state.isLocked);
    }

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _animator  = GetComponent<Animator>();
        _worldIcon = GetComponent<WorldIconTrigger>();

        _openRot   = Quaternion.Euler(openRotation);
        _closedRot = Quaternion.Euler(closedRotation);

        _state = startsLocked ? DoorState.Locked : DoorState.Default;

        // Sync initial icon visibility without going through RequestStateChange
        // (no network exists yet at Awake)
        _worldIcon?.SetVisible(_state.isLocked);
    }

    // ── Editor gizmos ─────────────────────────────────────────────────────
#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Vector3 pivot = transform.position;

        Quaternion worldClosed = transform.parent != null
            ? transform.parent.rotation * Quaternion.Euler(closedRotation)
            : Quaternion.Euler(closedRotation);

        Quaternion worldOpen = transform.parent != null
            ? transform.parent.rotation * Quaternion.Euler(openRotation)
            : Quaternion.Euler(openRotation);

        Gizmos.color = Color.blue;
        Gizmos.DrawLine(pivot, pivot + worldClosed * Vector3.forward * 0.6f);

        Gizmos.color = Color.green;
        Gizmos.DrawLine(pivot, pivot + worldOpen * Vector3.forward * 0.6f);

        if (_state.isLocked)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(pivot, 0.12f);
        }

        UnityEditor.Handles.color = Color.white;
        string state = _isAnimating      ? "Animating..."
                     : _state.isLocked   ? "Locked"
                     : _state.isOpen     ? "Open"
                                         : "Closed";
        UnityEditor.Handles.Label(pivot + Vector3.up * 0.3f, $"Door: {state}");
    }
#endif
}
