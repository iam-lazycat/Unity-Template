using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections;
using System;

/// <summary>
/// Handles examine mode: object floats in front of the camera.
///
/// Control scheme:
///   Mouse move       → rotate object freely (no hold required)
///   Scroll wheel     → zoom in / out (clamped to ZoomMin / ZoomMax)
///   ExitExamine key  → exit examine, returns to drag if came from drag
///
/// Features:
///   • Text UI opens automatically when examine starts
///   • Serialized lists of objects to enable/disable during examine
///   • Inspector zoom min/max clamps
///   • Examine position offset (shift object up/down/left/right in camera space)
/// </summary>
public class ExamineController : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Position")]
    [Tooltip("Default distance in front of the camera while examining.")]
    [SerializeField] private float examineDistance = 0.55f;

    [Tooltip("How fast the object moves to the examine anchor.")]
    [SerializeField] private float positionLerpSpeed = 18f;

    [Tooltip("Camera-space offset applied to the examine anchor position.\n" +
             "X = left/right,  Y = up/down,  Z = forward/back (stacks on top of examine distance).")]
    [SerializeField] private Vector3 examineOffset = Vector3.zero;

    [Header("Rotation")]
    [Tooltip("Mouse pixels → degrees. Free rotation — no button hold required.")]
    [SerializeField] private float rotateSensitivity = 0.25f;

    [Tooltip("How fast current rotation catches up to target. Higher = less lag.")]
    [SerializeField] private float rotationLerpSpeed = 20f;

    [Header("Zoom (Scroll Push/Pull)")]
    [Tooltip("Maximum zoom IN — closest the object can ever get to the camera.")]
    [SerializeField] private float zoomMin = 0.2f;

    [Tooltip("Maximum zoom OUT — furthest the object can ever be pushed from the camera.")]
    [SerializeField] private float zoomMax = 1.2f;

    [Tooltip("How sensitive the scroll wheel feels. Higher = faster zoom.")]
    [SerializeField] private float scrollSensitivity = 3f;

    [Tooltip("How smoothly the object glides to the new zoom distance. Lower = floatier.")]
    [SerializeField] private float zoomSmoothSpeed = 10f;

    [Header("Wall Avoidance")]
    [Tooltip("Geometry layers that block the examined object. Set to your walls/environment layer.")]
    [SerializeField] private LayerMask wallMask = -1;

    [Tooltip("Gap kept between the object's bounding sphere and any wall.")]
    [SerializeField] private float wallClearance = 0.05f;

    [Header("References (auto-found if blank)")]
    [SerializeField] private Camera playerCamera;
    [SerializeField] private InteractionManager interactionManager;
    [SerializeField] private PlayerInput playerInput;

    [Header("Input Actions")]
    [Tooltip("Action that exits examine mode. Typically your 'SecondaryInteract' or 'ExitExamine' action.")]
    [SerializeField] private InputActionReference exitExamineAction;

    [Header("Examine Blur")]
    [Tooltip("How long the blur takes to fade in when examine starts.")]
    [SerializeField] private float blurFadeInDuration = 0.35f;

    [Tooltip("How long the blur takes to fade out when examine ends.")]
    [SerializeField] private float blurFadeOutDuration = 0.25f;

    [Tooltip("Blur strength at peak. 8 = moderate, 15 = heavy.")]
    [SerializeField] private float blurStrength = 10f;

    [Header("Text UI")]
    [Tooltip("Root panel — shown automatically when examine starts.")]
    [SerializeField] private GameObject textUIPanel;
    [Tooltip("TMP_Text for the title.")]
    [SerializeField] private TMPro.TMP_Text textUITitle;
    [Tooltip("TMP_Text for the body.")]
    [SerializeField] private TMPro.TMP_Text textUIBody;
    [Tooltip("Divider object — only active when at least one text field is non-empty.")]
    [SerializeField] private GameObject textUIDivider;

    [Header("Examine Active Objects")]
    [Tooltip("GameObjects to ENABLE when examine starts and DISABLE when examine ends.\n" +
             "Add anything here — UI panels, overlays, hints, etc.")]
    [SerializeField] private GameObject[] examineEnableObjects;

    [Tooltip("GameObjects to DISABLE when examine starts and ENABLE when examine ends.\n" +
             "Add anything here — HUD, crosshair, player UI, etc.")]
    [SerializeField] private GameObject[] examineDisableObjects;

    // ── Public state ──────────────────────────────────────────────────────

    public bool IsExamining => _isExamining;

    /// <summary>
    /// Set by InteractionManager when the player picks up / drops a held item.
    /// Prevents camera rotation reset on examine exit from flinging the held object.
    /// </summary>
    public void SetPlayerHoldingItem(bool holding) => _playerIsHoldingItem = holding;

    // ── Events ────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when the player exits examine on an object that came from drag mode.
    /// Passes (objectToReturn). InteractionManager wires this to DragController.StartDragFromExamine.
    /// ExamineController itself has zero knowledge of DragController.
    /// </summary>
    public event Action<GameObject> OnWantsToReturnToDrag;

    /// <summary>
    /// Fired when examine starts on any object.
    /// InteractionManager uses this to notify HeldItemController of external examines.
    /// </summary>
    public event Action<GameObject> OnExamineStart;

    /// <summary>
    /// Fired when examine ends normally (not returning to drag).
    /// Passes (examinedObject). InteractionManager wires this to HeldItemController.ResumeHoldAfterExamine.
    /// </summary>
    public event Action<GameObject> OnExamineEnd;

    // ── Private state ─────────────────────────────────────────────────────

    private bool _isExamining;

    // Set by InteractionManager so ExamineController knows not to reset
    // camera rotation when the player is holding a carried item.
    private bool _playerIsHoldingItem;

    private GameObject _examinedObject;
    private Rigidbody _examinedRb;
    private WorldExaminable _examinedComponent;

    private Quaternion _currentRotation;
    private Quaternion _targetRotation;

    private Collider[] _disabledColliders;

    private bool _cameFromDrag;

    private float _inputGuardTimer;

    private FirstPersonController _fpsController;
    private FirstPersonCamera _fpsCamera;

    private float _objectBoundsRadius;

    // Zoom: _zoomTarget is where the player WANTS to be (scroll input)
    // _zoomActual smoothly follows it, then wall avoidance clamps the final position
    private float _zoomTarget;   // desired distance set by scroll
    private float _zoomActual;   // smoothed actual distance used for placement

    private Coroutine _blurCoroutine;
    private int[] _originalLayers;

    // SmoothDamp velocity for jitter-free position tracking
    private Vector3 _positionVelocity;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>();
        if (interactionManager == null) interactionManager = GetComponent<InteractionManager>();
        if (playerInput == null) playerInput = GetComponent<PlayerInput>();

        _fpsController = GetComponent<FirstPersonController>();
        _fpsCamera = GetComponent<FirstPersonCamera>();

        if (exitExamineAction != null)
            exitExamineAction.action.performed += _ => OnExitAction();
    }

    private void Update()
    {
        if (!_isExamining) return;

        if (_inputGuardTimer > 0f)
            _inputGuardTimer -= Time.deltaTime;

        HandleScroll();
        MoveToAnchor();
        UpdateRotation();
    }

    // ── Public API ────────────────────────────────────────────────────────

    public void StartExamine(GameObject target, bool fromDrag = false)
    {
        if (_isExamining) return;

        _cameFromDrag = fromDrag;
        _examinedObject = target;
        _examinedRb = target.GetComponent<Rigidbody>();
        _examinedComponent = target.GetComponent<WorldExaminable>();

        Quaternion startRot = (_examinedComponent != null && _examinedComponent.OverrideStartRotation)
            ? _examinedComponent.StartRotation
            : target.transform.rotation;

        _currentRotation = startRot;
        _targetRotation = startRot;
        target.transform.rotation = startRot;

        if (_examinedRb != null)
        {
            _examinedRb.isKinematic = false;
            _examinedRb.useGravity = false;
            _examinedRb.linearVelocity = Vector3.zero;
            _examinedRb.angularVelocity = Vector3.zero;
            _examinedRb.isKinematic = true;
        }

        DisableColliders(target);

        // Bounds
        _objectBoundsRadius = 0.1f;
        var renderers = target.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            Bounds combined = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                combined.Encapsulate(renderers[i].bounds);

            _objectBoundsRadius = Mathf.Max(combined.extents.x,
                                            combined.extents.y,
                                            combined.extents.z);
        }

        float actualDist = Vector3.Distance(playerCamera.transform.position,
                                            target.transform.position);
        // Seed zoom from examineDistance (inspector default), clamped to real distance so object never jumps on pickup
        _zoomTarget = Mathf.Clamp(examineDistance, zoomMin, zoomMax);
        _zoomActual = Mathf.Clamp(actualDist, zoomMin, zoomMax);
        _positionVelocity = Vector3.zero;

        _inputGuardTimer = Time.deltaTime > 0f ? Time.deltaTime : (1f / 60f);

        _fpsController?.SetMovementEnabled(false);
        _fpsCamera?.SetCameraEnabled(false);

        interactionManager.IsLocked = true;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        _isExamining = true;

        OnExamineStart?.Invoke(target);

        (target.GetComponent<WorldIconTrigger>() ?? target.GetComponentInParent<WorldIconTrigger>())?.SetInUse(true);

        SetExamineObjects(entering: true);
        OpenTextUI();
        FadeBlurIn();
        MoveToNoBlurLayer(target);
        FullScreenBlur.SetHasNoBlurObjects(true);
    }

    public void StopExamine()
    {
        if (!_isExamining) return;

        FadeBlurOut();
        RestoreNoBlurLayer(_examinedObject);
        FullScreenBlur.SetHasNoBlurObjects(false);

        CloseTextUI();
        SetExamineObjects(entering: false);
        RestoreColliders();

        if (_examinedRb != null)
        {
            _examinedRb.isKinematic = false;
            _examinedRb.useGravity = true;
        }

        if (_examinedObject != null)
            (_examinedObject.GetComponent<WorldIconTrigger>() ?? _examinedObject.GetComponentInParent<WorldIconTrigger>())?.SetInUse(false);

        RestorePlayer(skipCameraReset: _playerIsHoldingItem);

        var justExamined = _examinedObject;  // ← capture before clearing

        _examinedObject = null;
        _examinedRb = null;
        _examinedComponent = null;
        _cameFromDrag = false;
        _isExamining = false;

        OnExamineEnd?.Invoke(justExamined);  // ← fire after state is fully cleared
    }

    // ── Private: input ────────────────────────────────────────────────────

    private void OnExitAction()
    {
        if (!_isExamining || _inputGuardTimer > 0f) return;
        PerformExamineExit();
    }

    private void PerformExamineExit()
    {
        if (_cameFromDrag)
            ReturnToDrag();
        else
            StopExamine();
    }

    // ── Private: scroll / zoom ────────────────────────────────────────────

    private void HandleScroll()
    {
        float scroll = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) < 0.01f) return;

        // Apply scroll directly — no deltaTime, scroll events are discrete not continuous.
        // Normalize the raw scroll value (typically ±120) to a sensible per-notch amount.
        _zoomTarget -= (scroll / 120f) * scrollSensitivity * 0.1f;
        _zoomTarget = Mathf.Clamp(_zoomTarget, zoomMin, zoomMax);
    }

    // ── Private: position & rotation ─────────────────────────────────────

    private void MoveToAnchor()
    {
        if (_examinedObject == null) return;

        Transform cam = playerCamera.transform;
        Vector3 camPos = cam.position;

        // ── 1. Smooth _zoomActual toward _zoomTarget ───────────────────────
        _zoomActual = Mathf.Lerp(_zoomActual, _zoomTarget, Time.deltaTime * zoomSmoothSpeed);

        // ── 2. Wall avoidance ──────────────────────────────────────────────
        // Cast from camera using the object's bounds radius so the wall check
        // accounts for the object's actual size — prevents it slamming into
        // the player's face when a wall is detected behind a zoomed-out object.
        float castRadius = Mathf.Max(0.05f, _objectBoundsRadius);
        float wallSafeLimit = _zoomActual;

        if (Physics.SphereCast(camPos, castRadius, cam.forward,
                               out RaycastHit hit, _zoomActual + castRadius + wallClearance, wallMask,
                               QueryTriggerInteraction.Ignore))
        {
            // Pull back by the object's radius + clearance so the surface of the
            // object (not its centre) stays clear of the wall.
            wallSafeLimit = Mathf.Max(zoomMin, hit.distance - castRadius - wallClearance);
        }

        float finalDist = Mathf.Min(_zoomActual, wallSafeLimit);

        // ── 3. Build anchor with camera-space offset ───────────────────────
        Vector3 anchor = camPos
                       + cam.forward * (finalDist + examineOffset.z)
                       + cam.right * examineOffset.x
                       + cam.up * examineOffset.y;

        // ── 4. SmoothDamp instead of Lerp — framerate-independent, no jitter ─
        float smoothTime = 1f / positionLerpSpeed;
        _examinedObject.transform.position = Vector3.SmoothDamp(
            _examinedObject.transform.position,
            anchor,
            ref _positionVelocity,
            smoothTime);
    }

    private void UpdateRotation()
    {
        if (_examinedObject == null) return;

        Vector2 delta = Mouse.current.delta.ReadValue();
        if (delta.sqrMagnitude < 0.01f) return;

        bool allowX = _examinedComponent == null || _examinedComponent.AllowRotateX;
        bool allowY = _examinedComponent == null || _examinedComponent.AllowRotateY;

        if (allowY)
            _targetRotation = Quaternion.AngleAxis(-delta.x * rotateSensitivity,
                                                    playerCamera.transform.up) * _targetRotation;
        if (allowX)
            _targetRotation = Quaternion.AngleAxis(delta.y * rotateSensitivity,
                                                    playerCamera.transform.right) * _targetRotation;

        _currentRotation = Quaternion.Slerp(_currentRotation, _targetRotation,
                                            Time.deltaTime * rotationLerpSpeed);

        _examinedObject.transform.rotation = _currentRotation;
    }

    // ── Private: return to drag ───────────────────────────────────────────

    private void ReturnToDrag()
    {
        var objectToReturn = _examinedObject;

        FadeBlurOut();
        RestoreNoBlurLayer(objectToReturn);
        FullScreenBlur.SetHasNoBlurObjects(false);

        CloseTextUI();
        SetExamineObjects(entering: false);
        RestoreColliders();

        if (_examinedRb != null)
        {
            _examinedRb.isKinematic = false;
            _examinedRb.useGravity = false;
            _examinedRb.linearVelocity = Vector3.zero;
            _examinedRb.angularVelocity = Vector3.zero;
        }

        RestorePlayer();

        _examinedObject = null;
        _examinedRb = null;
        _examinedComponent = null;
        _cameFromDrag = false;
        _isExamining = false;

        OnWantsToReturnToDrag?.Invoke(objectToReturn);
    }

    // ── Private: text UI ─────────────────────────────────────────────────

    private void OpenTextUI()
    {
        string title = string.Empty;
        string body = string.Empty;

        if (_examinedComponent != null)
        {
            title = _examinedComponent.ExamineTitle ?? string.Empty;
            body = _examinedComponent.ExamineBody ?? string.Empty;
        }

        if (textUITitle != null) textUITitle.text = title;
        if (textUIBody != null) textUIBody.text = body;

        // Divider only shows when at least one text field has content
        bool hasAnyText = !string.IsNullOrEmpty(title) || !string.IsNullOrEmpty(body);
        if (textUIDivider != null) textUIDivider.SetActive(hasAnyText);

        if (textUIPanel != null) textUIPanel.SetActive(true);
    }

    private void CloseTextUI()
    {
        if (textUIPanel != null) textUIPanel.SetActive(false);
    }

    // ── Private: examine object lists ─────────────────────────────────────

    private void SetExamineObjects(bool entering)
    {
        if (examineEnableObjects != null)
            foreach (var go in examineEnableObjects)
                if (go != null) go.SetActive(entering);

        if (examineDisableObjects != null)
            foreach (var go in examineDisableObjects)
                if (go != null) go.SetActive(!entering);
    }

    // ── Private: colliders ────────────────────────────────────────────────

    private void DisableColliders(GameObject target)
    {
        var all = target.GetComponentsInChildren<Collider>();
        var toDisable = System.Array.FindAll(all, c => c.enabled);
        foreach (var c in toDisable) c.enabled = false;
        _disabledColliders = toDisable;
    }

    private void RestoreColliders()
    {
        if (_disabledColliders == null) return;
        foreach (var c in _disabledColliders)
            if (c != null) c.enabled = true;
        _disabledColliders = null;
    }

    // ── Private: player restore ───────────────────────────────────────────

    private void RestorePlayer(bool skipCameraReset = false)
    {
        _fpsController?.SetMovementEnabled(true);

        if (_fpsCamera != null)
        {
            // Skip ResetRotation if the player is holding an item — the hold point
            // is parented to the camera, so snapping the camera would fling the held item.
            if (!skipCameraReset)
                _fpsCamera.ResetRotation();
            _fpsCamera.SetCameraEnabled(true);
        }

        interactionManager.IsLocked = false;
        interactionManager.ForceRefresh();

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    // ── Private: NoBlur layer ─────────────────────────────────────────────

    private void MoveToNoBlurLayer(GameObject target)
    {
        int noBlurLayer = FullScreenBlur.NoBlurLayer;
        if (noBlurLayer == -1) return;

        var transforms = target.GetComponentsInChildren<Transform>(includeInactive: true);
        _originalLayers = new int[transforms.Length];

        for (int i = 0; i < transforms.Length; i++)
        {
            _originalLayers[i] = transforms[i].gameObject.layer;
            transforms[i].gameObject.layer = noBlurLayer;
        }
    }

    private void RestoreNoBlurLayer(GameObject target)
    {
        if (target == null || _originalLayers == null) return;

        var transforms = target.GetComponentsInChildren<Transform>(includeInactive: true);
        for (int i = 0; i < transforms.Length && i < _originalLayers.Length; i++)
            transforms[i].gameObject.layer = _originalLayers[i];

        _originalLayers = null;
    }

    // ── Private: blur ─────────────────────────────────────────────────────

    private void FadeBlurIn() => StartBlurFade(blurIn: true);
    private void FadeBlurOut() => StartBlurFade(blurIn: false);

    private void StartBlurFade(bool blurIn)
    {
        if (_blurCoroutine != null) StopCoroutine(_blurCoroutine);
        _blurCoroutine = StartCoroutine(FadeBlur(blurIn));
    }

    private IEnumerator FadeBlur(bool blurIn)
    {
        float duration = blurIn ? blurFadeInDuration : blurFadeOutDuration;
        float elapsed = 0f;
        float fromStrength = FullScreenBlur.Strength;
        float toStrength = blurIn ? blurStrength : 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
            FullScreenBlur.SetStrength(Mathf.Lerp(fromStrength, toStrength, t));
            yield return null;
        }

        FullScreenBlur.SetStrength(toStrength);
        _blurCoroutine = null;
    }
}