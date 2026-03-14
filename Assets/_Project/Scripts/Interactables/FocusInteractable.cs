using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections;

/// <summary>
/// Attach to any object the camera should smoothly focus on when interacted with.
/// Works for computers, notice boards, shrines, paintings, keypads — anything.
///
/// What it does:
///   1. Player interacts → camera smoothly moves to a focus point and looks at the target
///   2. Player can look around slightly (clamped pan — feels like leaning in)
///   3. Press Exit key (or right-click) → camera smoothly pulls back out
///
/// Setup per object:
///   • focusPoint   — empty GameObject placed where the camera should sit when focused
///   • lookTarget   — what the camera looks at (usually the object itself or its centre)
///   • Optional: hook OnFocusEnter/Exit events to toggle screens, lights, etc.
/// </summary>
public class FocusInteractable : MonoBehaviour, IInteractable
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Focus Setup")]
    [Tooltip("Where the camera travels to. Place an empty GameObject in front of the object.")]
    [SerializeField] private Transform focusPoint;

    [Tooltip("What the camera looks at while focused. Defaults to this object if blank.")]
    [SerializeField] private Transform lookTarget;

    [Tooltip("How fast the camera moves to/from the focus point.")]
    [SerializeField] private float travelSpeed = 3f;

    [Header("Look Around (while focused)")]
    [Tooltip("Allow the player to pan the camera slightly while focused.")]
    [SerializeField] private bool  allowLookAround    = true;

    [Tooltip("How far left/right the player can pan (degrees).")]
    [SerializeField] private float horizontalPanLimit = 30f;

    [Tooltip("How far up/down the player can pan (degrees).")]
    [SerializeField] private float verticalPanLimit   = 20f;

    [Tooltip("Mouse sensitivity while panning in focus mode.")]
    [SerializeField] private float panSensitivity     = 0.15f;

    [Header("Exit")]
    [Tooltip("Input action name to exit focus mode. Must exist in your Input Action Asset.")]
    [SerializeField] private string exitActionName = "SecondaryInteract";

    // ── Public state ──────────────────────────────────────────────────────

    public bool IsFocused => _isFocused;

    // ── Private state ─────────────────────────────────────────────────────

    private bool                  _isFocused;
    private bool                  _isTransitioning;

    private Camera                _camera;
    private Transform             _cameraTransform;
    private FirstPersonController _controller;
    private FirstPersonCamera     _fpsCamera;     // Fix 10: cached in Awake
    private InteractionManager    _interactionManager;
    private PlayerInput           _playerInput;   // Fix 10: cached in Awake

    // Saved camera state so we can return exactly where we came from
    private Vector3               _savedCameraPosition;
    private Quaternion            _savedCameraRotation;
    private Transform             _savedCameraParent;

    private WorldIconTrigger      _worldIcon;

    // Pan offsets while focused
    private float                 _panX;
    private float                 _panY;

    // Fix 11: base look rotation cached when focus starts — only valid if neither
    // focusPoint nor lookTarget moves, which is always the case for static scene objects.
    private Quaternion            _baseFocusRotation;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        // Default look target to self
        if (lookTarget == null) lookTarget = transform;

        // Auto-create a focus point if none assigned — sits 0.5m in front of object
        if (focusPoint == null)
        {
            var go = new GameObject("FocusPoint");
            go.transform.SetParent(transform);
            go.transform.localPosition = new Vector3(0f, 0f, -0.5f);
            focusPoint = go.transform;
#if UNITY_EDITOR
            Debug.LogWarning($"[FocusInteractable] No focusPoint assigned on {gameObject.name}. " +
                             "Auto-created one 0.5m in front — adjust in the Inspector.");
#endif
        }
    }

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt => "";

    public bool CanInteract(InteractionContext ctx) => !_isFocused && !_isTransitioning;

    public void OnInteract(InteractionContext ctx)
    {
        if (_isFocused || _isTransitioning) return;

        // These all live on the player, fetched from ctx so this object
        // doesn't need any reference to the player at all before interaction.
        _camera             = ctx.PlayerCamera;
        _cameraTransform    = _camera.transform;
        _controller         = ctx.Controller;
        _interactionManager = ctx.Manager;
        _fpsCamera          = ctx.Player.GetComponent<FirstPersonCamera>();
        _playerInput        = ctx.Player.GetComponent<PlayerInput>();
        _worldIcon          = GetComponent<WorldIconTrigger>() ?? GetComponentInParent<WorldIconTrigger>();

        // Bind exit input
        if (_playerInput != null)
            _playerInput.actions[exitActionName].performed += OnExitPerformed;

        StartCoroutine(TransitionTo());
    }

    public void OnSecondaryInteract(InteractionContext ctx) => ExitFocus();

    public void OnFocusEnter(InteractionContext ctx) { }
    public void OnFocusExit(InteractionContext ctx)  { }

    // ── Transition in ─────────────────────────────────────────────────────

    private IEnumerator TransitionTo()
    {
        _isTransitioning = true;

        // Lock player immediately — no movement or look during travel
        _controller?.SetMovementEnabled(false);
        _fpsCamera?.SetCameraEnabled(false);
        _interactionManager.IsLocked = true;

        // Save where the camera came from
        _savedCameraPosition = _cameraTransform.position;
        _savedCameraRotation = _cameraTransform.rotation;
        _savedCameraParent   = _cameraTransform.parent;

        // Detach camera from player so we can move it freely
        _cameraTransform.SetParent(null);

        Vector3    targetPos = focusPoint.position;
        Quaternion targetRot = Quaternion.LookRotation(lookTarget.position - focusPoint.position);

        // Smooth travel to focus point
        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * travelSpeed;
            _cameraTransform.position = Vector3.Lerp(_savedCameraPosition, targetPos, Smoothstep(t));
            _cameraTransform.rotation = Quaternion.Slerp(_savedCameraRotation, targetRot, Smoothstep(t));
            yield return null;
        }

        _cameraTransform.position = targetPos;
        _cameraTransform.rotation = targetRot;

        _panX = 0f;
        _panY = 0f;

        // Fix 11: cache the base look rotation once here — focusPoint and lookTarget
        // are static scene objects and never move, so recomputing every Update frame
        // (a LookRotation + subtraction) is wasted work.
        _baseFocusRotation = targetRot;

        _isFocused       = true;
        _isTransitioning = false;

        // Hide icon — we're now fully focused on this object
        _worldIcon?.SetInUse(true);
    }

    // ── Update: pan while focused ─────────────────────────────────────────

    private void Update()
    {
        if (!_isFocused || _isTransitioning) return;
        if (!allowLookAround) return;

        Vector2 delta = Mouse.current.delta.ReadValue();

        // Use the camera controller's sensitivity so it feels consistent
        float sens = _fpsCamera != null ? _fpsCamera.MouseSensitivity * 0.1f : panSensitivity;

        _panX = Mathf.Clamp(_panX + delta.x * sens, -horizontalPanLimit, horizontalPanLimit);
        _panY = Mathf.Clamp(_panY - delta.y * sens, -verticalPanLimit,   verticalPanLimit);

        // Apply pan as rotation offset from the cached base look direction (Fix 11)
        Quaternion panOffset = Quaternion.Euler(_panY, _panX, 0f);

        _cameraTransform.rotation = _baseFocusRotation * panOffset;
    }

    // ── Exit focus ────────────────────────────────────────────────────────

    private void OnExitPerformed(InputAction.CallbackContext _) => ExitFocus();

    public void ExitFocus()
    {
        if (!_isFocused || _isTransitioning) return;
        StartCoroutine(TransitionBack());
    }

    private IEnumerator TransitionBack()
    {
        _isTransitioning = true;
        _isFocused       = false;

        // Unbind exit input
        if (_playerInput != null)
            _playerInput.actions[exitActionName].performed -= OnExitPerformed;

        Vector3    fromPos = _cameraTransform.position;
        Quaternion fromRot = _cameraTransform.rotation;

        float t = 0f;
        while (t < 1f)
        {
            t += Time.deltaTime * travelSpeed;
            _cameraTransform.position = Vector3.Lerp(fromPos, _savedCameraPosition, Smoothstep(t));
            _cameraTransform.rotation = Quaternion.Slerp(fromRot, _savedCameraRotation, Smoothstep(t));
            yield return null;
        }

        // Re-attach camera to player
        _cameraTransform.SetParent(_savedCameraParent);
        _cameraTransform.position = _savedCameraPosition;
        _cameraTransform.rotation = _savedCameraRotation;

        // Restore player
        _controller?.SetMovementEnabled(true);
        _fpsCamera?.SetCameraEnabled(true);
        _interactionManager.IsLocked = false;
        _interactionManager.ForceRefresh();

        // Reveal icon — focus session is done
        _worldIcon?.SetInUse(false);
        _worldIcon = null;

        _isTransitioning = false;
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    /// Smooth easing (smoothstep) so the camera doesn't snap at start/end
    private static float Smoothstep(float t) =>
        Mathf.Clamp01(t * t * (3f - 2f * t));

// Fix 12: Gizmos code must be editor-only — was included in builds unnecessarily
#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (focusPoint == null || lookTarget == null) return;

        // Show where the camera will sit
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(focusPoint.position, 0.05f);

        // Show the look direction
        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(focusPoint.position, lookTarget.position);

        // Show pan limits (horizontal arc)
        if (allowLookAround)
        {
            Gizmos.color = new Color(0f, 1f, 1f, 0.3f);
            Vector3 dir = (lookTarget.position - focusPoint.position).normalized;
            Quaternion left  = Quaternion.Euler(0, -horizontalPanLimit, 0);
            Quaternion right = Quaternion.Euler(0,  horizontalPanLimit, 0);
            Gizmos.DrawLine(focusPoint.position, focusPoint.position + left  * dir * 0.4f);
            Gizmos.DrawLine(focusPoint.position, focusPoint.position + right * dir * 0.4f);
        }
    }
#endif
}
