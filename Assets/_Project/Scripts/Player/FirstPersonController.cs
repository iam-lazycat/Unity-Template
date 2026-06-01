using UnityEngine;
using UnityEngine.InputSystem;
using System;

// MULTIPLAYER: wrap input handling in an IsOwner check
// Local player: runs normally
// Remote players: disable this component, drive transform via NetworkTransform instead
// if (!IsOwner) return; // add this at the top of Update when extending to NetworkBehaviour


[RequireComponent(typeof(CharacterController))]
[RequireComponent(typeof(PlayerInput))]
public class FirstPersonController : MonoBehaviour
{
    // ── State snapshot passed to events and readable by other systems ─────

    public struct ControllerState
    {
        public bool IsGrounded;
        public bool IsCrouching;
        public bool IsSprinting;
        public bool CanJump;
        public float CurrentSpeed;
        public Vector3 Velocity;
        public float CoyoteTimeRemaining;
        public float JumpBufferRemaining;
    }

    [Header("References")]
    [SerializeField] private MovementSettings settings;

    // ── Debug ─────────────────────────────────────────────────────────────
    [Header("Debug")]
    [SerializeField] private bool debugMode = false;

    [Tooltip("Draw ground check capsule, velocity arrow, and state labels in the Scene view.")]
    [SerializeField] private bool showGizmos = true;

    [Tooltip("Print grounded state, speed, and velocity to the console every frame.")]
    [SerializeField] private bool logGroundState = false;

    [Tooltip("Print a message every time the grounded state changes.")]
    [SerializeField] private bool logGroundStateChange = true;

    [Tooltip("Print a message every time the player jumps or lands.")]
    [SerializeField] private bool logJumpLand = true;

    [Tooltip("Print a message every time sprint or crouch state changes.")]
    [SerializeField] private bool logMovementState = false;

    // Events — OnPlayerJump now carries a state snapshot so listeners don't
    // re-query the controller a frame later and get stale data.
    public event Action<ControllerState> OnPlayerJump;
    public event Action OnLand;
    public event Action OnCrouchStart;
    public event Action OnCrouchEnd;
    public event Action<bool> OnSprintToggle;
    public event Action<float> OnMovement;

    // Input values
    private Vector2 moveInput;
    private float verticalVelocity;
    private bool jumpPressed;
    private bool sprintPressed;
    private bool crouchPressed;

    // State tracking
    private bool isSprinting;
    private bool isCrouching;
    private bool isGrounded;
    private bool wasGrounded;
    private float currentSpeed;
    private Vector3 velocity;
    private float targetHeight;
    private float currentHeight;
    private float jumpCooldown = 0f;

    // ── Coyote time ───────────────────────────────────────────────────────
    private float coyoteTimer = 0f;
    private bool canCoyoteJump = false;

    // ── Jump buffer ───────────────────────────────────────────────────────
    private float jumpBufferTimer = 0f;

    // Runtime overrides
    private bool _canWalk = true;
    private bool _canRun = true;
    private bool _canCrouch = true;
    private bool _canJump = true;

    // Components
    private CharacterController controller;
    private PlayerInput playerInput;

    // ── Properties ────────────────────────────────────────────────────────

    public bool IsGrounded => isGrounded;
    public bool CanJump => _canJump;
    public bool IsSprinting => isSprinting;
    public bool IsCrouching => isCrouching;
    public float CurrentSpeed => currentSpeed;
    public Vector3 Velocity => velocity;
    public bool IsMoving => isGrounded && currentSpeed > 0.1f;

    // Single snapshot read — consumers get a consistent view of the same frame.
    // PlayerAnimatorController reads this once per Update rather than polling
    // individual properties at different points in the frame.
    public ControllerState State => new ControllerState
    {
        IsGrounded = isGrounded,
        IsCrouching = isCrouching,
        IsSprinting = isSprinting,
        CanJump = _canJump,
        CurrentSpeed = currentSpeed,
        Velocity = velocity,
        CoyoteTimeRemaining = coyoteTimer,
        JumpBufferRemaining = jumpBufferTimer,
    };


    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        playerInput = GetComponent<PlayerInput>();

        var actions = playerInput.actions;

        actions["Move"].performed += ctx => moveInput = ctx.ReadValue<Vector2>();
        actions["Move"].canceled += ctx => moveInput = Vector2.zero;
        actions["Jump"].performed += ctx =>
        {
            if (!_canJump) return;
            jumpBufferTimer = settings.enableJumpBuffer ? settings.jumpBufferTime : float.Epsilon;
        };

        actions["Sprint"].performed += ctx => sprintPressed = true;
        actions["Sprint"].canceled += ctx => sprintPressed = false;
        actions["Crouch"].performed += ctx => crouchPressed = true;
        actions["Crouch"].canceled += ctx => crouchPressed = false;

        if (settings == null)
        {
            Debug.LogError("MovementSettings not assigned on " + gameObject.name);
            enabled = false;
            return;
        }

        currentHeight = settings.standingHeight;
        targetHeight = settings.standingHeight;
        controller.height = currentHeight;
        controller.stepOffset = settings.stepOffset;

        _canWalk = settings.canWalk;
        _canRun = settings.canRun;
        _canCrouch = settings.canCrouch;
        _canJump = settings.canJump;
    }

    private void Update()
    {
        CheckGround();
        ApplyGravity();
        HandleCrouch();
        HandleMovement();

        controller.Move(velocity * Time.deltaTime);

        OnMovement?.Invoke(currentSpeed);

        if (isGrounded && !wasGrounded)
        {
            OnLand?.Invoke();
            if (debugMode && logJumpLand)
                Debug.Log($"[FPC] Landed | speed={currentSpeed:F2} | vertVel={verticalVelocity:F2}");
        }

        if (debugMode && logGroundStateChange && isGrounded != wasGrounded)
            Debug.Log($"[FPC] Grounded → {isGrounded} | pos={transform.position}");

        wasGrounded = isGrounded;

        if (debugMode && logGroundState)
            Debug.Log($"[FPC] grounded={isGrounded} speed={currentSpeed:F2} vel={velocity} vertVel={verticalVelocity:F2}");
    }

    // ── Ground Check ──────────────────────────────────────────────────────

    private void CheckGround()
    {
        if (jumpCooldown > 0f)
        {
            jumpCooldown -= Time.deltaTime;
            isGrounded = false;
            UpdateCoyoteTimer(false);
            return;
        }

        float radius = controller.radius * 0.9f;
        Vector3 origin = transform.position + controller.center;
        float castLength = (controller.height / 2f) - radius + settings.groundCheckDistance;

        bool groundHit = Physics.CapsuleCast(
            origin + Vector3.up * 0.01f,
            origin - Vector3.up * 0.01f,
            radius,
            Vector3.down,
            castLength,
            settings.groundMask,
            QueryTriggerInteraction.Ignore
        );

        isGrounded = groundHit;
        UpdateCoyoteTimer(groundHit);
    }

    private void UpdateCoyoteTimer(bool groundHit)
    {
        if (groundHit)
        {
            coyoteTimer = settings.coyoteTime;
            canCoyoteJump = true;
        }
        else
        {
            coyoteTimer -= Time.deltaTime;
            if (coyoteTimer <= 0f)
                canCoyoteJump = false;
        }
    }

    // ── Crouch ────────────────────────────────────────────────────────────

    private void HandleCrouch()
    {
        if (!_canCrouch) return;

        bool wasCrouching = isCrouching;

        if (settings.crouchHoldMode)
        {
            if (crouchPressed)
                isCrouching = true;
            else if (isCrouching && CanStandUp())
                isCrouching = false;
        }
        else
        {
            if (crouchPressed)
            {
                if (isCrouching)
                { if (CanStandUp()) isCrouching = false; }
                else
                    isCrouching = true;
            }
        }

        if (isCrouching) { targetHeight = settings.crouchHeight; isSprinting = false; }
        else { targetHeight = settings.standingHeight; }

        if (!settings.crouchHoldMode) crouchPressed = false;

        float previousHeight = controller.height;
        currentHeight = Mathf.Lerp(controller.height, targetHeight,
                                   Time.deltaTime * settings.crouchTransitionSpeed);

        float heightDifference = currentHeight - previousHeight;
        controller.height = currentHeight;
        controller.center += new Vector3(0, heightDifference / 2f, 0);

        if (isCrouching && !wasCrouching)
        {
            OnCrouchStart?.Invoke();
            if (debugMode && logMovementState) Debug.Log("[FPC] Crouch START");
        }
        else if (!isCrouching && wasCrouching)
        {
            OnCrouchEnd?.Invoke();
            if (debugMode && logMovementState) Debug.Log("[FPC] Crouch END");
        }
    }

    private bool CanStandUp()
    {
        float radius = controller.radius * 0.95f;
        float feetY = transform.position.y + controller.center.y - (controller.height * 0.5f);

        Vector3 capsuleBottom = new Vector3(transform.position.x, feetY + radius, transform.position.z);
        Vector3 capsuleTop = new Vector3(transform.position.x, feetY + settings.standingHeight - radius, transform.position.z);

        Collider[] hits = Physics.OverlapCapsule(capsuleBottom, capsuleTop, radius, ~0,
                                                 QueryTriggerInteraction.Ignore);
        foreach (Collider hit in hits)
        {
            if (hit.transform.IsChildOf(transform) || hit.transform == transform) continue;
            return false;
        }
        return true;
    }

    // ── Movement ──────────────────────────────────────────────────────────

    private void HandleMovement()
    {
        if (!_canWalk) return;

        if (_canRun)
        {
            bool wasSprinting = isSprinting;

            if (!_canRun || isCrouching)
                isSprinting = false;
            else if (settings.sprintHoldMode)
                isSprinting = sprintPressed && isGrounded;
            else if (sprintPressed && isGrounded)
                isSprinting = !isSprinting;

            if (isSprinting != wasSprinting)
            {
                OnSprintToggle?.Invoke(isSprinting);
                if (debugMode && logMovementState)
                    Debug.Log($"[FPC] Sprint → {isSprinting}");
            }

            if (!settings.sprintHoldMode) sprintPressed = false;
        }

        float targetSpeed = GetTargetSpeed();
        Vector3 inputDir = new Vector3(moveInput.x, 0f, moveInput.y).normalized;
        Vector3 moveDir = transform.TransformDirection(inputDir);

        if (isGrounded)
        {
            velocity.x = moveDir.x * targetSpeed;
            velocity.z = moveDir.z * targetSpeed;
        }
        else if (settings.enableAirControl)
        {
            float airSpeed = targetSpeed * settings.airControl;
            velocity.x = Mathf.Lerp(velocity.x, moveDir.x * airSpeed, Time.deltaTime * 2f);
            velocity.z = Mathf.Lerp(velocity.z, moveDir.z * airSpeed, Time.deltaTime * 2f);
        }

        currentSpeed = new Vector3(velocity.x, 0, velocity.z).magnitude;

        if (jumpBufferTimer > 0f)
            jumpBufferTimer -= Time.deltaTime;

        bool canJumpNow = isGrounded || (settings.enableCoyoteTime && canCoyoteJump && coyoteTimer > 0f);

        if (_canJump && jumpBufferTimer > 0f && canJumpNow)
        {
            jumpBufferTimer = 0f;

            if (isCrouching && CanStandUp())
            {
                isCrouching = false;
            }

            verticalVelocity = settings.jumpForce;
            jumpCooldown = 0.1f;
            canCoyoteJump = false;

            // Fire with a snapshot so the animator reads the state AT the moment
            // of jump, not one frame later when values may have already changed.
            OnPlayerJump?.Invoke(State);
        }
        jumpPressed = false;
    }

    private float GetTargetSpeed()
    {
        if (isCrouching) return settings.crouchSpeed;
        if (isSprinting && _canRun) return settings.runSpeed;
        return settings.walkSpeed;
    }

    // ── Gravity ───────────────────────────────────────────────────────────

    private void ApplyGravity()
    {
        if (isGrounded)
        {
            if (verticalVelocity < 0) verticalVelocity = -2f;
        }
        else
        {
            verticalVelocity -= settings.gravity * Time.deltaTime;
        }
        velocity.y = verticalVelocity;
    }

    // ── Rigidbody push ────────────────────────────────────────────────────

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        Rigidbody body = hit.collider.attachedRigidbody;
        if (body == null || body.isKinematic) return;
        if (hit.moveDirection.y < -0.3f) return;

        Vector3 pushDir = new Vector3(hit.moveDirection.x, 0, hit.moveDirection.z);
        if (pushDir.sqrMagnitude < 0.01f) return;

        body.AddForce(pushDir * settings.pushPower, ForceMode.Impulse);
    }

    // ── Public API ────────────────────────────────────────────────────────

    public void SetMovementEnabled(bool enabled)
    {
        _canWalk = enabled;
        if (!enabled) { moveInput = Vector2.zero; velocity.x = 0f; velocity.z = 0f; }
    }

    public void SetSprintEnabled(bool enabled)
    {
        _canRun = enabled;
        if (!enabled) isSprinting = false;
    }

    public void SetCrouchEnabled(bool enabled)
    {
        _canCrouch = enabled;
        if (!enabled && isCrouching && CanStandUp())
        { isCrouching = false; targetHeight = settings.standingHeight; }
    }

    public void SetJumpEnabled(bool enabled)
    {
        _canJump = enabled;

        if (!enabled)
        {
            jumpBufferTimer = 0f;
            canCoyoteJump = false;
        }
    }

    public void SetCoyoteTimeEnabled(bool enabled) => settings.enableCoyoteTime = enabled;
    public void SetJumpBufferEnabled(bool enabled)
    {
        settings.enableJumpBuffer = enabled;
        if (!enabled) jumpBufferTimer = 0f;
    }

    public void ForceStopMovement()
    {
        velocity = Vector3.zero;
        verticalVelocity = 0f;
        moveInput = Vector2.zero;
        isSprinting = false;
    }

    // ── Gizmos ────────────────────────────────────────────────────────────

    private void OnDrawGizmosSelected()
    {
        if (!showGizmos || settings == null) return;

        float radius = controller != null ? controller.radius * 0.9f : 0.27f;
        float height = controller != null ? controller.height : settings.standingHeight;
        Vector3 center = controller != null ? controller.center : Vector3.up * (height / 2f);
        Vector3 origin = transform.position + center;
        float castLength = (height / 2f) - radius + settings.groundCheckDistance;

        Vector3 castTop = origin + Vector3.up * 0.01f;
        Vector3 castBottom = origin - Vector3.up * 0.01f;
        Vector3 castEnd = origin - Vector3.up * castLength;

        Gizmos.color = isGrounded ? Color.green : Color.red;
        Gizmos.DrawWireSphere(castTop, radius);
        Gizmos.DrawWireSphere(castBottom, radius);
        Gizmos.DrawWireSphere(castEnd, radius);

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(castBottom, castEnd);

        if (Application.isPlaying)
        {
            Gizmos.color = Color.cyan;
            Gizmos.DrawRay(transform.position + Vector3.up, velocity * 0.25f);

            float cr = radius * 0.95f;
            float feetY = transform.position.y + center.y - (height * 0.5f);
            Gizmos.color = isCrouching ? Color.yellow : Color.cyan;
            Gizmos.DrawWireSphere(new Vector3(transform.position.x, feetY + cr, transform.position.z), cr);
            Gizmos.DrawWireSphere(new Vector3(transform.position.x, feetY + settings.standingHeight - cr, transform.position.z), cr);
        }
    }
}