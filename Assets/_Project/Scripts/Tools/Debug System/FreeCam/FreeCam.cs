using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace LazyCat.FreeCam
{

    /// <summary>
    /// Developer free camera.
    /// Toggle on/off with the assigned InputAction — restores the player camera exactly on exit.
    ///
    /// SETUP:
    ///   1. Add to any persistent GameObject (e.g. your Free Cam root).
    ///   2. Assign toggleAction (any InputActionReference, no PlayerInput needed).
    ///   3. Assign playerCamera — the camera to suppress while free cam is active.
    ///   4. Optionally assign playerController to disable movement while free cam is active.
    ///
    /// CONTROLS (while active):
    ///   WASD / Arrow keys  — move
    ///   Q / E              — move down / up
    ///   Mouse drag (RMB)   — look
    ///   Scroll wheel       — change move speed
    ///   Left Shift         — fast mode (speedMultiplier)
    /// </summary>
    [AddComponentMenu("Tools/LazyCat/Free Cam/Free Cam")]
public class FreeCam : MonoBehaviour
{
    // ─────────────────────────────────────────────────────────────────────
    // INSPECTOR
    // ─────────────────────────────────────────────────────────────────────

    [Header("Input")]
    [SerializeField] private InputActionReference toggleAction;

    [Header("References")]
    [SerializeField] private Camera              playerCamera;
    [SerializeField] private MonoBehaviour       playerController;
    [SerializeField] private MonoBehaviour       playerCameraScript;

    [Header("Movement")]
    [SerializeField] private float moveSpeed       = 10f;
    [SerializeField] private float speedMultiplier = 3f;
    [SerializeField] private float scrollSpeedStep = 2f;
    [SerializeField] private float minSpeed        = 1f;
    [SerializeField] private float maxSpeed        = 100f;

    [Header("Look")]
    [SerializeField] private float lookSensitivity = 0.2f;
    [SerializeField] private float smoothTime      = 0.05f;

    [Header("Spawn")]
    [SerializeField] private float spawnForwardOffset = 0.5f;

    // ─────────────────────────────────────────────────────────────────────
    // PUBLIC STATE
    // ─────────────────────────────────────────────────────────────────────

    public static bool IsActive { get; private set; }

    // ─────────────────────────────────────────────────────────────────────
    // PRIVATE STATE
    // ─────────────────────────────────────────────────────────────────────

    private Camera     _freeCamCamera;
    private Transform  _freeCamTransform;

    // Saved player state — restored on exit
    private Vector3    _savedPlayerCamPos;
    private Quaternion _savedPlayerCamRot;
    private bool       _savedControllerState;
    private bool       _savedCameraScriptState;
    private CursorLockMode _savedCursorLock;
    private bool           _savedCursorVisible;

    // Look
    private float _yaw;
    private float _pitch;
    private float _smoothYaw;
    private float _smoothPitch;
    private float _yawVel;
    private float _pitchVel;

    private float _currentSpeed;

    // ─────────────────────────────────────────────────────────────────────
    // LIFECYCLE
    // ─────────────────────────────────────────────────────────────────────

    private void Awake()
    {
        _currentSpeed = moveSpeed;

        BuildFreeCamObject();

        if (toggleAction != null)
            toggleAction.action.performed += _ => Toggle();
    }

    private void OnDestroy()
    {
        if (toggleAction != null)
            toggleAction.action.performed -= _ => Toggle();
    }

    private void Update()
    {
        if (!IsActive) return;

        HandleScroll();
        HandleMovement();
        HandleLook();
    }

    // ─────────────────────────────────────────────────────────────────────
    // PUBLIC API
    // ─────────────────────────────────────────────────────────────────────

    public void Toggle()
    {
        if (IsActive) Deactivate();
        else          Activate();
    }

    public void Activate()
    {
        if (IsActive) return;

        // Save player state
        if (playerCamera != null)
        {
            _savedPlayerCamPos = playerCamera.transform.position;
            _savedPlayerCamRot = playerCamera.transform.rotation;
            playerCamera.gameObject.SetActive(false);
        }

        _savedControllerState = playerController != null && playerController.enabled;
        if (playerController != null) playerController.enabled = false;

        _savedCameraScriptState = playerCameraScript != null && playerCameraScript.enabled;
        if (playerCameraScript != null) playerCameraScript.enabled = false;

        _savedCursorLock    = Cursor.lockState;
        _savedCursorVisible = Cursor.visible;

        // Spawn free cam at player camera position
        Vector3 spawnPos = playerCamera != null
            ? playerCamera.transform.position + playerCamera.transform.forward * spawnForwardOffset
            : Vector3.zero;
        Quaternion spawnRot = playerCamera != null ? playerCamera.transform.rotation : Quaternion.identity;

        _freeCamTransform.position = spawnPos;
        _freeCamTransform.rotation = spawnRot;

        _yaw   = _smoothYaw   = spawnRot.eulerAngles.y;
        _pitch = _smoothPitch = spawnRot.eulerAngles.x;
        if (_pitch > 180f) _pitch -= 360f;

        _freeCamCamera.gameObject.SetActive(true);

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible   = false;

        IsActive = true;

        Debug.Log("[FreeCam] Activated");
    }

    public void Deactivate()
    {
        if (!IsActive) return;

        _freeCamCamera.gameObject.SetActive(false);

        // Restore player
        if (playerCamera != null)
        {
            playerCamera.transform.position = _savedPlayerCamPos;
            playerCamera.transform.rotation = _savedPlayerCamRot;
            playerCamera.gameObject.SetActive(true);
        }

        if (playerController  != null) playerController.enabled  = _savedControllerState;
        if (playerCameraScript != null) playerCameraScript.enabled = _savedCameraScriptState;

        Cursor.lockState = _savedCursorLock;
        Cursor.visible   = _savedCursorVisible;

        IsActive = false;

        Debug.Log("[FreeCam] Deactivated — player camera restored");
    }

    // ─────────────────────────────────────────────────────────────────────
    // PRIVATE
    // ─────────────────────────────────────────────────────────────────────

    private void HandleMovement()
    {
        var kb = Keyboard.current;
        if (kb == null) return;

        float speed = _currentSpeed * (kb.leftShiftKey.isPressed ? speedMultiplier : 1f);

        Vector3 dir = Vector3.zero;
        if (kb.wKey.isPressed || kb.upArrowKey.isPressed)    dir += _freeCamTransform.forward;
        if (kb.sKey.isPressed || kb.downArrowKey.isPressed)  dir -= _freeCamTransform.forward;
        if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) dir += _freeCamTransform.right;
        if (kb.aKey.isPressed || kb.leftArrowKey.isPressed)  dir -= _freeCamTransform.right;
        if (kb.eKey.isPressed) dir += Vector3.up;
        if (kb.qKey.isPressed) dir -= Vector3.up;

        if (dir.sqrMagnitude > 0f)
            _freeCamTransform.position += dir.normalized * speed * Time.deltaTime;
    }

    private void HandleLook()
    {
        if (Mouse.current == null) return;

        // RMB held to look (feels natural — you can still click UI debug stuff without spinning)
        if (!Mouse.current.rightButton.isPressed) return;

        Vector2 delta = Mouse.current.delta.ReadValue();

        _yaw   += delta.x * lookSensitivity;
        _pitch -= delta.y * lookSensitivity;
        _pitch  = Mathf.Clamp(_pitch, -89f, 89f);

        _smoothYaw   = Mathf.SmoothDampAngle(_smoothYaw,   _yaw,   ref _yawVel,   smoothTime);
        _smoothPitch = Mathf.SmoothDampAngle(_smoothPitch, _pitch, ref _pitchVel, smoothTime);

        _freeCamTransform.rotation = Quaternion.Euler(_smoothPitch, _smoothYaw, 0f);
    }

    private void HandleScroll()
    {
        if (Mouse.current == null) return;

        float scroll = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) < 0.01f) return;

        _currentSpeed = Mathf.Clamp(_currentSpeed + (scroll > 0f ? scrollSpeedStep : -scrollSpeedStep),
                                    minSpeed, maxSpeed);
    }

    private void BuildFreeCamObject()
    {
        var go = new GameObject("FreeCam_Camera");
        go.transform.SetParent(null);
        DontDestroyOnLoad(go);

        _freeCamCamera    = go.AddComponent<Camera>();
        _freeCamTransform = go.transform;

        if (playerCamera != null)
        {
            _freeCamCamera.fieldOfView         = playerCamera.fieldOfView;
            _freeCamCamera.nearClipPlane       = playerCamera.nearClipPlane;
            _freeCamCamera.farClipPlane        = playerCamera.farClipPlane;
            _freeCamCamera.backgroundColor     = playerCamera.backgroundColor;
            _freeCamCamera.clearFlags          = playerCamera.clearFlags;
            _freeCamCamera.renderingPath       = playerCamera.renderingPath;
            _freeCamCamera.allowHDR            = playerCamera.allowHDR;
            _freeCamCamera.allowMSAA           = playerCamera.allowMSAA;
            _freeCamCamera.useOcclusionCulling = playerCamera.useOcclusionCulling;

            // Copy URP-specific settings (post processing, anti-aliasing, etc.)
            var srcURP = playerCamera.GetComponent<UniversalAdditionalCameraData>();
            if (srcURP != null)
            {
                var dstURP = go.AddComponent<UniversalAdditionalCameraData>();
                dstURP.renderPostProcessing  = srcURP.renderPostProcessing;
                dstURP.antialiasing          = srcURP.antialiasing;
                dstURP.antialiasingQuality   = srcURP.antialiasingQuality;
                dstURP.renderShadows         = srcURP.renderShadows;
                dstURP.requiresDepthTexture  = srcURP.requiresDepthTexture;
                dstURP.requiresColorTexture  = srcURP.requiresColorTexture;
                dstURP.volumeLayerMask       = srcURP.volumeLayerMask;
                dstURP.volumeTrigger         = srcURP.volumeTrigger;
            }
        }

        go.SetActive(false);
    }
}

} // namespace LazyCat.FreeCam
