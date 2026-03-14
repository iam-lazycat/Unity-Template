using UnityEngine;
using UnityEngine.InputSystem;
using System;

[RequireComponent(typeof(PlayerInput))]
public class FirstPersonCamera : MonoBehaviour
{
    [Header("Camera Settings")]
    [SerializeField] private Transform cameraHolder;
    [SerializeField] private Camera playerCamera;

    [Header("Mouse Look")]
    [SerializeField] private float mouseSensitivity = 2f;
    [SerializeField] private float smoothing = 1.5f;
    [SerializeField] private bool invertY = false;

    [Header("Height Settings")]
    [SerializeField] private float standingHeight = 1.6f;
    [SerializeField] private float crouchHeight = 1.0f;
    [SerializeField] private float heightSmoothSpeed = 8f;

    [Header("Look Constraints")]
    [SerializeField] private float minVerticalAngle = -90f;
    [SerializeField] private float maxVerticalAngle = 90f;

    [Header("Head Bob")]
    [SerializeField] private bool enableHeadBob = true;
        [SerializeField] private float walkBobSpeed = 10f;
        [SerializeField] private float walkBobAmountY = 0.04f;
        [SerializeField] private float walkBobAmountX = 0.022f;
        [SerializeField] private float walkBobRoll = 0.6f;

    [SerializeField] private float sprintBobSpeed = 14f;
    [SerializeField] private float sprintBobAmountY = 0.07f;
    [SerializeField] private float sprintBobAmountX = 0.04f;
    [SerializeField] private float sprintBobRoll = 1.2f;

    [SerializeField] private float crouchBobSpeed = 7f;
    [SerializeField] private float crouchBobAmountY = 0.02f;
    [SerializeField] private float crouchBobAmountX = 0.01f;
    [SerializeField] private float crouchBobRoll = 0.3f;

    [SerializeField] private float bobSmoothing = 10f;

    [Header("Idle Sway")]
        [SerializeField] private bool enableIdleSway = true;
    [SerializeField] private float idleSwaySpeed = 0.6f;
    [SerializeField] private float idleSwayAmountX = 0.012f;
    [SerializeField] private float idleSwayAmountY = 0.006f;

    [Header("Head Tilt")]
    [SerializeField] private bool enableHeadTilt = true;
    [SerializeField] private float tiltAmount = 1.5f;
    [SerializeField] private float tiltSpeed = 5f;

    [Header("Camera Sway")]
    [SerializeField] private bool enableSway = true;
    [SerializeField] private float swayAmount = 0.02f;
    [SerializeField] private float swaySmoothing = 6f;

    [Header("Landing Effect")]
    [SerializeField] private bool enableLandingKick = true;
    [SerializeField] private float landingKickAmount = 0.1f;
    [SerializeField] private float landingKickSpeed = 8f;

    [Header("Micro Breathing")]
    [SerializeField] private bool enableBreathing = true;
    [SerializeField] private float breathingSpeed = 1.2f;
    [SerializeField] private float breathingAmount = 0.01f;

    [Header("FOV Effects")]
    [SerializeField] private bool enableFOVKick = true;
    [SerializeField] private float baseFOV = 75f;
    [SerializeField] private float sprintFOVIncrease = 5f;
    [SerializeField] private float fovChangeSpeed = 3f;

    private Vector2 lookInput;

    private float targetHeight;

    private Vector2 currentRotation;
    private Vector2 smoothedRotation;
    private Vector2 rotationVelocity;

    private float yaw;
    private float pitch;
    private Vector2 lookVelocity;

    private float bobTimer;
    private float bobAmplitude;     // 0-1 multiplier — fades in/out smoothly instead of timer reset
    private Vector3 bobOffset;
    private Vector3 bobRotOffset;
    private float targetBobSpeed;
    private float targetBobAmountY;
    private float targetBobAmountX;
    private float targetBobRoll;
    private Vector3 originalCameraPosition;

    private float idleSwayTime;

    private float currentTilt;
    private float targetTilt;

    private Vector3 swayPosition;

    private float landingOffset;
    private float landingVelocity;

    private float breathingTimer;

    private float targetFOV;
    private float currentFOV;

    private FirstPersonController controller;

    public float MouseSensitivity
    {
        get => mouseSensitivity;
        set => mouseSensitivity = Mathf.Clamp(value, 0.1f, 10f);
    }

    public bool InvertY
    {
        get => invertY;
        set => invertY = value;
    }

    public float Pitch => pitch;


    private void Awake()
    {
        PlayerInput playerInput = GetComponent<PlayerInput>();
        if (playerInput != null)
        {
            playerInput.notificationBehavior = PlayerNotifications.SendMessages;
        }

        if (cameraHolder == null)
        {
            GameObject holderObj = new GameObject("CameraHolder");
            cameraHolder = holderObj.transform;
            cameraHolder.SetParent(transform);
            cameraHolder.localPosition = new Vector3(0, standingHeight, 0);
            targetHeight = standingHeight;
        }

        if (playerCamera == null)
        {
            playerCamera = GetComponentInChildren<Camera>();
            if (playerCamera == null)
            {
                GameObject camObj = new GameObject("PlayerCamera");
                camObj.transform.SetParent(cameraHolder);
                camObj.transform.localPosition = Vector3.zero;
                camObj.transform.localRotation = Quaternion.identity;
                playerCamera = camObj.AddComponent<Camera>();
            }
        }

        originalCameraPosition = playerCamera.transform.localPosition;

        yaw   = transform.eulerAngles.y;
        pitch = cameraHolder.localEulerAngles.x;
        if (pitch > 180f) pitch -= 360f;

        targetFOV = baseFOV;
        currentFOV = baseFOV;
        playerCamera.fieldOfView = baseFOV;

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;

        controller = GetComponent<FirstPersonController>();
        if (controller != null)
        {
            controller.OnLand += OnPlayerLand;
            controller.OnSprintToggle += OnSprintToggled;
        }
    }

    private void OnDestroy()
    {
        if (controller != null)
        {
            controller.OnLand -= OnPlayerLand;
            controller.OnSprintToggle -= OnSprintToggled;
        }
    }

    private void Update()
    {
        HandleMouseLook();
        HandleHeadBob();
        HandleSway();
        HandleLandingKick();
        HandleFOV();
        HandleCameraHeight();
    }

    private void HandleMouseLook()
    {
        float mouseX = lookInput.x * mouseSensitivity * 0.1f;
        float mouseY = lookInput.y * mouseSensitivity * 0.1f;

        if (!invertY)
            mouseY = -mouseY;

        if (smoothing <= 0f)
        {
            yaw += mouseX;
            pitch += mouseY;
        }
        else
        {
            float smoothTime = Mathf.Max(0.001f, 1f / (smoothing * 10f));
            lookVelocity = Vector2.SmoothDamp(
                lookVelocity,
                new Vector2(mouseX, mouseY),
                ref rotationVelocity,
                smoothTime
            );

            yaw   += lookVelocity.x;
            pitch += lookVelocity.y;
        }

        pitch = Mathf.Clamp(pitch, minVerticalAngle, maxVerticalAngle);

        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        cameraHolder.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }
    private void HandleCameraHeight()
    {
        if (controller == null) return;

        targetHeight = controller.IsCrouching ? crouchHeight : standingHeight;

        Vector3 currentPos = cameraHolder.localPosition;

        float newY = Mathf.Lerp(
            currentPos.y,
            targetHeight,
            Time.deltaTime * heightSmoothSpeed
        );

        cameraHolder.localPosition = new Vector3(0, newY, 0);
    }

    private void HandleHeadBob()
    {
        if (!enableHeadBob || controller == null)
        {
            bobAmplitude = Mathf.Lerp(bobAmplitude, 0f, Time.deltaTime * bobSmoothing);
            bobOffset    = Vector3.Lerp(bobOffset,    Vector3.zero, Time.deltaTime * bobSmoothing);
            bobRotOffset = Vector3.Lerp(bobRotOffset, Vector3.zero, Time.deltaTime * bobSmoothing);
            ApplyCameraOffsets();
            return;
        }

        bool isMoving = controller.IsGrounded && controller.CurrentSpeed > 0.1f;

        if (isMoving)
        {
            if (controller.IsSprinting)
            {
                targetBobSpeed   = sprintBobSpeed;
                targetBobAmountY = sprintBobAmountY;
                targetBobAmountX = sprintBobAmountX;
                targetBobRoll    = sprintBobRoll;
            }
            else if (controller.IsCrouching)
            {
                targetBobSpeed   = crouchBobSpeed;
                targetBobAmountY = crouchBobAmountY;
                targetBobAmountX = crouchBobAmountX;
                targetBobRoll    = crouchBobRoll;
            }
            else
            {
                targetBobSpeed   = walkBobSpeed;
                targetBobAmountY = walkBobAmountY;
                targetBobAmountX = walkBobAmountX;
                targetBobRoll    = walkBobRoll;
            }

            bobAmplitude = Mathf.Lerp(bobAmplitude, 1f, Time.deltaTime * bobSmoothing);
        }
        else
        {
            bobAmplitude = Mathf.Lerp(bobAmplitude, 0f, Time.deltaTime * bobSmoothing);
        }

        // wave position is preserved and snaps to nothing when you start again.
        float speedFactor = isMoving ? controller.CurrentSpeed / 6f : 0.15f;
        bobTimer += Time.deltaTime * targetBobSpeed * speedFactor;

        float verticalBob   = -Mathf.Abs(Mathf.Sin(bobTimer))  * targetBobAmountY * bobAmplitude;
        float horizontalBob =  Mathf.Cos(bobTimer * 0.5f)      * targetBobAmountX * bobAmplitude;
        float rollBob       = -Mathf.Sin(bobTimer * 0.5f)      * targetBobRoll    * bobAmplitude;

        bobOffset    = Vector3.Lerp(bobOffset,    new Vector3(horizontalBob, verticalBob, 0f), Time.deltaTime * bobSmoothing);
        bobRotOffset = Vector3.Lerp(bobRotOffset, new Vector3(0f, 0f, rollBob),               Time.deltaTime * bobSmoothing);

        ApplyCameraOffsets();

        if (enableHeadTilt)
            HandleHeadTilt();
        else
            currentTilt = Mathf.Lerp(currentTilt, 0f, Time.deltaTime * tiltSpeed);
    }

    private void ApplyCameraOffsets()
    {
        Vector3 idleOffset = Vector3.zero;
        if (enableIdleSway)
        {
            float moveFade = controller != null
                ? Mathf.InverseLerp(0.3f, 0.05f, controller.CurrentSpeed)
                : 1f;

            if (moveFade > 0f)
            {
                idleSwayTime += Time.deltaTime * idleSwaySpeed;
                float sx = (Mathf.PerlinNoise(idleSwayTime,          0.5f) - 0.5f) * 2f * idleSwayAmountX * moveFade;
                float sy = (Mathf.PerlinNoise(0.5f,          idleSwayTime) - 0.5f) * 2f * idleSwayAmountY * moveFade;
                idleOffset = new Vector3(sx, sy, 0f);
            }
        }

        Vector3 breathOffset = Vector3.zero;
        if (enableBreathing && controller != null && controller.CurrentSpeed < 0.1f)
        {
            breathingTimer += Time.deltaTime * breathingSpeed;
            breathOffset.y  = Mathf.Sin(breathingTimer) * breathingAmount;
        }

        playerCamera.transform.localPosition =
            originalCameraPosition + bobOffset + swayPosition + idleOffset + breathOffset + Vector3.up * landingOffset;

        Vector3 euler = playerCamera.transform.localEulerAngles;
        euler.z = bobRotOffset.z + currentTilt;
        playerCamera.transform.localEulerAngles = euler;
    }

    private void HandleHeadTilt()
    {
        if (controller == null) return;

        targetTilt  = -lookInput.x * tiltAmount;
        currentTilt = Mathf.Lerp(currentTilt, targetTilt, Time.deltaTime * tiltSpeed);
    }

    private void HandleSway()
    {
        if (!enableSway) return;

        Vector3 targetSway = new Vector3(
            -lookInput.x * swayAmount,
            -lookInput.y * swayAmount,
            lookInput.x * swayAmount * 0.5f
        );

        swayPosition = Vector3.Lerp(swayPosition, targetSway, Time.deltaTime * swaySmoothing);
    }

    private void HandleLandingKick()
    {
        if (!enableLandingKick) return;

        landingOffset = Mathf.SmoothDamp(landingOffset, 0f, ref landingVelocity, 1f / landingKickSpeed);
    }

    private void HandleFOV()
    {
        if (!enableFOVKick || controller == null) return;

        // holding sprint key while standing still
        bool actuallySprintMoving = controller.IsSprinting
                                 && controller.IsGrounded
                                 && controller.CurrentSpeed > 0.5f;

        targetFOV = actuallySprintMoving ? baseFOV + sprintFOVIncrease : baseFOV;

        currentFOV = Mathf.Lerp(currentFOV, targetFOV, Time.deltaTime * fovChangeSpeed);
        playerCamera.fieldOfView = currentFOV;
    }

    private void OnPlayerLand()
    {
        if (enableLandingKick)
        {
            landingOffset = -landingKickAmount;
            landingVelocity = 0f;
        }
    }

    private void OnSprintToggled(bool isSprinting)
    {
    }

    public void OnLook(InputValue value)
    {
        lookInput = value.Get<Vector2>();
    }

    // Public methods for external control
    public void SetCameraEnabled(bool enabled)
    {
        this.enabled = enabled;
    }

    public void SetHeadBobEnabled(bool enabled)
    {
        enableHeadBob = enabled;
    }

    public void SetSwayEnabled(bool enabled)
    {
        enableSway = enabled;
    }

    public void SetFOVKickEnabled(bool enabled)
    {
        enableFOVKick = enabled;
        if (!enabled)
        {
            targetFOV = baseFOV;
        }
    }

    public void SetFOV(float fov)
    {
        baseFOV = fov;
        targetFOV = fov;
    }

    public void AddCameraShake(float intensity, float duration)
    {
        // Hook for external camera shake system
        // Implement your own camera shake coroutine here
    }

    public void ResetRotation()
    {
        smoothedRotation = Vector2.zero;
        currentRotation = Vector2.zero;
        rotationVelocity = Vector2.zero;
    }
}