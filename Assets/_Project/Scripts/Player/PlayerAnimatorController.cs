using UnityEngine;

// MULTIPLAYER: on remote players, read VelocityX/Z/Speed/IsCrouching/IsSprinting
// from NetworkVariables synced by the owner, then set them here on the remote copy.
// The animator driving logic stays identical — only the data source changes.


[RequireComponent(typeof(FirstPersonController))]
public class PlayerAnimatorController : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("References")]
    [Tooltip("Animator on the CharacterMesh child — NOT on this GameObject.")]
    [SerializeField] private Animator animator;

    [Header("Smoothing")]
    [Tooltip("How quickly VelocityX/Z catch up to input. Lower = floatier.")]
    [SerializeField] private float velocityDampTime = 0.1f;

    [Tooltip("How quickly Speed parameter catches up. Affects blend tree responsiveness.")]
    [SerializeField] private float speedDampTime = 0.05f;

    [Header("Speed Thresholds")]
    [Tooltip("Matches your MovementSettings.walkSpeed — blend tree walk/run boundary.")]
    [SerializeField] private float walkSpeedThreshold = 3.5f;

    [Tooltip("Matches your MovementSettings.runSpeed — blend tree run/sprint boundary.")]
    [SerializeField] private float runSpeedThreshold = 6f;

#if UNITY_EDITOR
    [Header("Debug")]
    [SerializeField] private bool logParameters = false;
#endif

    // ── Animator parameter hashes ─────────────────────────────────────────

    private static readonly int HashVelocityX = Animator.StringToHash("VelocityX");
    private static readonly int HashVelocityZ = Animator.StringToHash("VelocityZ");
    private static readonly int HashSpeed = Animator.StringToHash("Speed");
    private static readonly int HashIsGrounded = Animator.StringToHash("IsGrounded");
    private static readonly int HashIsCrouching = Animator.StringToHash("IsCrouching");
    private static readonly int HashIsSprinting = Animator.StringToHash("IsSprinting");
    private static readonly int HashIsJumping = Animator.StringToHash("IsJumping");

    // ── Private state ─────────────────────────────────────────────────────

    private FirstPersonController _controller;

    private float _smoothVelocityX;
    private float _smoothVelocityZ;
    private float _smoothSpeed;

    private float _velX;
    private float _velZ;
    private float _velSpeed;
    private float _jumpCooldown;

    // Cached values used by UpdateCrouchSprint to detect divergence
    private bool _isSprinting;
    private bool _isCrouching;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _controller = GetComponent<FirstPersonController>();

        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator == null)
        {
            Debug.LogError("[PlayerAnimatorController] No Animator found. " +
                           "Assign it in the Inspector or add it to a child GameObject.");
            enabled = false;
            return;
        }

        _controller.OnPlayerJump += HandleJump;
        _controller.OnLand += OnLand;

        // Crouch and sprint are now reconciled every frame by UpdateCrouchSprint,
        // so these events are no longer needed for correctness. They are kept wired
        // only if you want low-latency sub-frame hooks (e.g. audio, VFX). If you
        // have no such hooks, remove these two lines and the handlers below.
        _controller.OnCrouchStart += OnCrouchStart;
        _controller.OnCrouchEnd += OnCrouchEnd;
        _controller.OnSprintToggle += OnSprintToggle;
    }

    private void OnDestroy()
    {
        if (_controller == null) return;

        _controller.OnPlayerJump -= HandleJump;
        _controller.OnLand -= OnLand;
        _controller.OnCrouchStart -= OnCrouchStart;
        _controller.OnCrouchEnd -= OnCrouchEnd;
        _controller.OnSprintToggle -= OnSprintToggle;
    }

    private void Update()
    {
        if (_jumpCooldown > 0f) _jumpCooldown -= Time.deltaTime;

        // Single snapshot per frame — all decisions below read the same state.
        // This eliminates the race condition where individual property reads
        // could straddle a physics/controller update mid-frame.
        FirstPersonController.ControllerState state = _controller.State;

        UpdateLocomotion(state);
        UpdateGrounded(state);
        UpdateCrouchSprint(state);  // authoritative reconciler — catches API-forced changes too

#if UNITY_EDITOR
        if (logParameters) LogParams(state);
#endif
    }

    // ══════════════════════════ Locomotion ════════════════════════════════

    private void UpdateLocomotion(FirstPersonController.ControllerState state)
    {
        Vector3 localVelocity = transform.InverseTransformDirection(state.Velocity);

        float normalizedX = NormalizeVelocity(localVelocity.x);
        float normalizedZ = NormalizeVelocity(localVelocity.z);

        _smoothVelocityX = Mathf.SmoothDamp(_smoothVelocityX, normalizedX, ref _velX, velocityDampTime);
        _smoothVelocityZ = Mathf.SmoothDamp(_smoothVelocityZ, normalizedZ, ref _velZ, velocityDampTime);
        _smoothSpeed = Mathf.SmoothDamp(_smoothSpeed, state.CurrentSpeed, ref _velSpeed, speedDampTime);

        animator.SetFloat(HashVelocityX, _smoothVelocityX);
        animator.SetFloat(HashVelocityZ, _smoothVelocityZ);
        animator.SetFloat(HashSpeed, _smoothSpeed);
    }

    private void UpdateGrounded(FirstPersonController.ControllerState state)
    {
        animator.SetBool(HashIsGrounded, state.IsGrounded);
    }

    // Reconciles crouch/sprint every frame from the authoritative controller state.
    // This catches divergence caused by public API calls (SetCrouchEnabled, ForceStop, etc.)
    // that don't fire events. Events are now fast hints; this is the source of truth.
    private void UpdateCrouchSprint(FirstPersonController.ControllerState state)
    {
        if (_isCrouching != state.IsCrouching)
        {
            _isCrouching = state.IsCrouching;
            animator.SetBool(HashIsCrouching, _isCrouching);
        }

        if (_isSprinting != state.IsSprinting)
        {
            _isSprinting = state.IsSprinting;
            animator.SetBool(HashIsSprinting, _isSprinting);
        }
    }

    // ══════════════════════════ Event Handlers ════════════════════════════

    // Gate 1: controller already validated physics (CanJump, grounded/coyote, buffer).
    // Gate 2: animator validates its own preconditions before accepting the trigger.
    // Both must pass — neither blindly trusts the other.
    private void HandleJump(FirstPersonController.ControllerState state)
    {
        // Gate 1 — controller must have permitted the jump
        if (!state.CanJump) return;

        // Gate 2 — animator-side cooldown (prevents double-trigger on same landing frame)
        if (_jumpCooldown > 0f) return;

        // Gate 3 — animator re-confirms grounded or coyote window at the moment of the event.
        // Mirrors the controller's own canJumpNow check so both systems agree independently.
        bool groundedOrCoyote = state.IsGrounded || state.CoyoteTimeRemaining > 0f;
        if (!groundedOrCoyote) return;

        // Gate 4 — reject if the animator is in a state tagged NoJump
        // (e.g. landing recovery, crouch transition, cinematic lock).
        // Tag states in the Animator Controller with "NoJump" to block jump triggers.
        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        if (current.IsTag("NoJump")) return;

        _jumpCooldown = 0.6f;
        animator.ResetTrigger(HashIsJumping);
        animator.SetTrigger(HashIsJumping);
    }

    private void OnLand()
    {
        // Landing is handled deterministically by IsGrounded in UpdateGrounded().
        // Add landing-specific effects here (e.g. impact VFX, camera shake) if needed.
    }

    // These are now fast hints only. UpdateCrouchSprint reconciles every frame
    // and is the authoritative source. Safe to remove if you have no sub-frame hooks.
    private void OnCrouchStart() { /* UpdateCrouchSprint handles it */ }
    private void OnCrouchEnd() { /* UpdateCrouchSprint handles it */ }
    private void OnSprintToggle(bool _) { /* UpdateCrouchSprint handles it */ }

    // ══════════════════════════ Helpers ═══════════════════════════════════

    /// <summary>
    /// Maps a velocity component to blend tree space:
    ///   0          → 0     (idle)
    ///   walkSpeed  → ±0.5  (walk positions in blend tree)
    ///   runSpeed   → ±1.0  (run positions)
    ///   beyond run → ±1.5  (sprint positions)
    /// </summary>
    private float NormalizeVelocity(float v)
    {
        if (Mathf.Abs(v) < 0.01f) return 0f;

        float sign = Mathf.Sign(v);
        float abs = Mathf.Abs(v);

        if (abs <= walkSpeedThreshold)
            return sign * Mathf.InverseLerp(0f, walkSpeedThreshold, abs) * 0.5f;

        if (abs <= runSpeedThreshold)
            return sign * Mathf.Lerp(0.5f, 1f, Mathf.InverseLerp(walkSpeedThreshold, runSpeedThreshold, abs));

        return sign * Mathf.Clamp(Mathf.Lerp(1f, 1.5f, Mathf.InverseLerp(runSpeedThreshold, runSpeedThreshold * 1.2f, abs)), 1f, 1.5f);
    }

#if UNITY_EDITOR
    private void LogParams(FirstPersonController.ControllerState state)
    {
        Debug.Log($"[AnimCtrl] VelX={_smoothVelocityX:F2} VelZ={_smoothVelocityZ:F2} " +
                  $"Speed={_smoothSpeed:F2} Grounded={state.IsGrounded} " +
                  $"Crouch={_isCrouching} Sprint={_isSprinting} " +
                  $"CoyoteT={state.CoyoteTimeRemaining:F2} JumpBuf={state.JumpBufferRemaining:F2}");
    }
#endif
}