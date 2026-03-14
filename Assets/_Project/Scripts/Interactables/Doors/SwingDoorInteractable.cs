using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Phasmophobia-style swing door with momentum, body push, and latch snap.
/// Works with CharacterController-based players — no Rigidbody needed.
///
/// Setup:
///   - Attach to door pivot GameObject
///   - Assign the player transform in the inspector or it auto-finds via ctx
///
/// Multiplayer-ready: all syncable state lives in _state (DoorState struct).
/// To go multiplayer: NetworkBehaviour + NetworkVariable<DoorState> +
/// RequestStateChange() as ServerRpc. Nothing else changes.
/// </summary>
public class SwingDoorInteractable : MonoBehaviour, IInteractable
{
    [Header("Swing Limits")]
    [SerializeField] private float minAngle = 0f;
    [SerializeField] private float maxAngle = 95f;

    [Header("Momentum Feel")]
    [Tooltip("How much mouse input accelerates the door. Lower = heavier.")]
    [SerializeField] private float dragForce = 120f;

    [Tooltip("Resistance while holding — prevents velocity stacking. Higher = more control.")]
    [SerializeField] private float grabbedDamping = 8f;

    [Tooltip("Friction when released. Higher = stops faster.")]
    [SerializeField] private float releasedFriction = 3f;

    [Tooltip("Max degrees per second the door can swing.")]
    [SerializeField] private float maxAngularVelocity = 200f;

    [Header("Body Collision")]
    [Tooltip("How hard the player body pushes the door when walking into it.")]
    [SerializeField] private float bodyPushForce = 60f;

    [Tooltip("Distance from door pivot within which the player body pushes the door.")]
    [SerializeField] private float bodyPushRadius = 1.2f;

    [Header("Latch Snap")]
    [Tooltip("Door snaps fully closed when below this angle and velocity is low.")]
    [SerializeField] private float latchAngle = 3f;

    [Tooltip("Max velocity to trigger latch snap.")]
    [SerializeField] private float latchVelocityThreshold = 15f;

    [Header("Auto Close")]
    [Tooltip("Door drifts closed when released below this angle. 0 = disabled.")]
    [SerializeField] private float autoCloseAngle = 0f;

    [Tooltip("Force pulling door closed during auto-close.")]
    [SerializeField] private float autoCloseForce = 40f;

    [Header("Lock")]
    [SerializeField] private bool  startsLocked       = false;
    [SerializeField] private float lockedReleaseDelay = 0.4f;

    [Header("Animator (optional — locked rattle only)")]
    [SerializeField] private string lockedTrigger = "Locked";

    [Header("References (auto-found from ctx if blank)")]
    [SerializeField] private Camera             playerCamera;
    [SerializeField] private InteractionManager interactionManager;

    // MULTIPLAYER: replace with NetworkVariable<DoorState>
    private DoorState _state = DoorState.Default;

    private float             _angularVelocity;
    private bool              _grabbedWhileLocked;
    private float             _lockedReleaseTimer;

    private Animator          _animator;
    private WorldIconTrigger  _worldIcon;
    private FirstPersonCamera _fpsCamera;
    private Transform         _playerTransform;

    public bool  IsLocked     => _state.isLocked;
    public bool  IsGrabbed    => _state.isGrabbed;
    public float OpenFraction => Mathf.InverseLerp(minAngle, maxAngle, _state.angle);

    public void SetLocked(bool locked)
    {
        var next = _state;
        next.isLocked = locked;
        RequestStateChange(next);
    }

    public void SetOpenFraction(float t)
    {
        if (_state.isGrabbed) return;
        _angularVelocity = 0f;
        var next = _state;
        next.angle = Mathf.Lerp(minAngle, maxAngle, Mathf.Clamp01(t));
        RequestStateChange(next);
    }

#if UNITY_EDITOR
    [ContextMenu("Lock Door")]   private void DebugLock()   => SetLocked(true);
    [ContextMenu("Unlock Door")] private void DebugUnlock() => SetLocked(false);
#endif

    public string InteractionPrompt                   => "";
    public bool   CanInteract(InteractionContext ctx) => !_state.isGrabbed;

    public void OnInteract(InteractionContext ctx)
    {
        if (_state.isGrabbed) return;

        if (playerCamera       == null) playerCamera       = ctx.PlayerCamera;
        if (interactionManager == null) interactionManager = ctx.Manager;
        _fpsCamera       = ctx.Player.GetComponent<FirstPersonCamera>();
        _playerTransform = ctx.Player.transform;

        _worldIcon?.SuppressNextInteract();
        _worldIcon?.SetInUse(true);

        var next = _state;
        next.isGrabbed = true;
        next.grabberID = 0; // MULTIPLAYER: ctx.Player.NetworkObjectId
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

    protected virtual void OnLockedInteract()
    {
        if (_animator != null && !string.IsNullOrEmpty(lockedTrigger))
        {
            _animator.ResetTrigger(lockedTrigger);
            _animator.SetTrigger(lockedTrigger);
        }
    }

    /// <summary>
    /// Multiplayer: [ServerRpc] private void RequestStateChange(DoorState next) => _netState.Value = next;
    /// Subscribe: _netState.OnValueChanged += (_, s) => ApplyState(s);
    /// </summary>
    private void RequestStateChange(DoorState next) => ApplyState(next);

    private void ApplyState(DoorState next)
    {
        _state = next;
        _worldIcon?.SetVisible(_state.isLocked);
        transform.localRotation = Quaternion.Euler(0f, _state.angle, 0f);
    }

    private void Awake()
    {
        _animator  = GetComponent<Animator>();
        _worldIcon = GetComponent<WorldIconTrigger>();
        _state     = startsLocked ? DoorState.Locked : DoorState.Default;
        _worldIcon?.SetVisible(_state.isLocked);
        transform.localRotation = Quaternion.Euler(0f, _state.angle, 0f);
    }

    private void Update()
    {
        if (_grabbedWhileLocked)
        {
            _lockedReleaseTimer -= Time.deltaTime;
            if (_lockedReleaseTimer <= 0f || !Mouse.current.leftButton.isPressed)
                Release();
            return;
        }

        if (_state.isGrabbed)
        {
            if (!Mouse.current.leftButton.isPressed)
            {
                Release();
                return;
            }

            Vector2 mouseDelta = Mouse.current.delta.ReadValue();
            Vector3 mouseWorld = playerCamera.transform.right * mouseDelta.x
                               + playerCamera.transform.up * mouseDelta.y;

            Vector3 playerToDoor = transform.position - _playerTransform.position;
            playerToDoor.y = 0f;
            playerToDoor.Normalize();

            float sideSign = Mathf.Sign(Vector3.Dot(playerToDoor, transform.parent != null
                ? transform.parent.right
                : Vector3.right));

            Vector3 openAxis = Vector3.Cross(playerToDoor, Vector3.up) * -sideSign;

            float mouseInput = Vector3.Dot(mouseWorld, openAxis);
            float targetVelocity = mouseInput * dragForce;
            _angularVelocity = Mathf.Lerp(_angularVelocity, targetVelocity, grabbedDamping * Time.deltaTime);
        }
        else
        {
            if (_playerTransform != null)
            {
                float dist = Vector3.Distance(
                    new Vector3(_playerTransform.position.x, 0, _playerTransform.position.z),
                    new Vector3(transform.position.x, 0, transform.position.z));

                if (dist < bodyPushRadius)
                {
                    Vector3 toPlayer = (_playerTransform.position - transform.position);
                    toPlayer.y = 0f;
                    Vector3 fixedRight = transform.parent != null ? transform.parent.right : Vector3.right;
                    float pushSign = Vector3.Dot(toPlayer.normalized, fixedRight);

                    float proximity = 1f - Mathf.Clamp01(dist / bodyPushRadius);
                    _angularVelocity += pushSign * bodyPushForce * proximity * Time.deltaTime;
                }
            }

            if (autoCloseAngle > 0f && _state.angle > minAngle && _state.angle < autoCloseAngle)
                _angularVelocity -= autoCloseForce * Time.deltaTime;

            _angularVelocity = Mathf.MoveTowards(_angularVelocity, 0f,
                                                  releasedFriction * Time.deltaTime * 60f);
        }

        _angularVelocity = Mathf.Clamp(_angularVelocity, -maxAngularVelocity, maxAngularVelocity);

        float newAngle = _state.angle + _angularVelocity * Time.deltaTime;

        if (newAngle < latchAngle && Mathf.Abs(_angularVelocity) < latchVelocityThreshold)
        {
            newAngle = minAngle;
            _angularVelocity = 0f;
        }

        if (newAngle <= minAngle) { newAngle = minAngle; if (_angularVelocity < 0) _angularVelocity = 0f; }
        if (newAngle >= maxAngle) { newAngle = maxAngle; if (_angularVelocity > 0) _angularVelocity = 0f; }

        var next = _state;
        next.angle = newAngle;
        RequestStateChange(next);
    }

    private void Release()
    {
        _grabbedWhileLocked = false;
        _worldIcon?.SetInUse(false);
        playerCamera       = null;
        _fpsCamera         = null;
        interactionManager = null;
        _playerTransform   = null;

        var next = _state;
        next.isGrabbed = false;
        next.grabberID = -1;
        RequestStateChange(next);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Vector3 pivot     = transform.position;
        Vector3 parentFwd = transform.parent != null ? transform.parent.forward : Vector3.forward;

        Vector3 minDir = transform.parent != null
            ? transform.parent.rotation * Quaternion.Euler(0, minAngle, 0) * Vector3.forward
            : Quaternion.Euler(0, minAngle, 0) * Vector3.forward;

        Vector3 maxDir = transform.parent != null
            ? transform.parent.rotation * Quaternion.Euler(0, maxAngle, 0) * Vector3.forward
            : Quaternion.Euler(0, maxAngle, 0) * Vector3.forward;

        Vector3 curDir = transform.parent != null
            ? transform.parent.rotation * Quaternion.Euler(0, _state.angle, 0) * Vector3.forward
            : Quaternion.Euler(0, _state.angle, 0) * Vector3.forward;

        UnityEditor.Handles.color = new Color(0f, 1f, 0f, 0.07f);
        UnityEditor.Handles.DrawSolidArc(pivot, Vector3.up, minDir, maxAngle - minAngle, 0.7f);

        Gizmos.color = Color.blue;
        Gizmos.DrawLine(pivot, pivot + minDir * 0.8f);
        UnityEditor.Handles.Label(pivot + minDir * 0.85f, "Closed");

        Gizmos.color = Color.green;
        Gizmos.DrawLine(pivot, pivot + maxDir * 0.8f);
        UnityEditor.Handles.Label(pivot + maxDir * 0.85f, "Open");

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(pivot, pivot + curDir * 0.8f);

        // Latch zone arc
        if (latchAngle > 0f)
        {
            UnityEditor.Handles.color = new Color(1f, 0.5f, 0f, 0.2f);
            UnityEditor.Handles.DrawSolidArc(pivot, Vector3.up, minDir, latchAngle, 0.5f);
            UnityEditor.Handles.color = new Color(1f, 0.5f, 0f);
            UnityEditor.Handles.Label(pivot + minDir * 0.5f + Vector3.up * 0.1f, "Latch");
        }

        // Parent right — mouse input axis
        Vector3 parentRight = transform.parent != null ? transform.parent.right : Vector3.right;
        Gizmos.color = new Color(1f, 0.5f, 0f);
        Gizmos.DrawLine(pivot, pivot + parentRight * 0.7f);
        UnityEditor.Handles.Label(pivot + parentRight * 0.75f, "Mouse axis");

        // Body push radius
        Gizmos.color = new Color(0f, 0.8f, 1f, 0.3f);
        Gizmos.DrawWireSphere(pivot, bodyPushRadius);
        UnityEditor.Handles.color = new Color(0f, 0.8f, 1f);
        UnityEditor.Handles.Label(pivot + Vector3.right * bodyPushRadius, "Body push");

        if (_state.isLocked)
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(pivot, 0.12f);
        }

        UnityEditor.Handles.color = Color.white;
        string label = _state.isGrabbed
            ? $"Grabbed | {_state.angle:F0}° | vel:{_angularVelocity:F0}°/s"
            : _state.isLocked ? "Locked"
            : $"Free | {_state.angle:F0}° | vel:{_angularVelocity:F0}°/s";
        UnityEditor.Handles.Label(pivot + Vector3.up * 0.45f, $"Swing Door: {label}");
    }

    private void OnValidate()
    {
        if (minAngle >= maxAngle)
            Debug.LogWarning($"[SwingDoor] '{name}': minAngle must be less than maxAngle.");
    }
#endif
}
