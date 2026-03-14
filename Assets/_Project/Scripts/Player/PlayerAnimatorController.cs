using UnityEngine;

// MULTIPLAYER: on remote players, read VelocityX/Z/Speed/IsCrouching/IsSprinting
// from NetworkVariables synced by the owner, then set them here on the remote copy
// The animator driving logic stays identical — only the data source changes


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
    [SerializeField] private float runSpeedThreshold  = 6f;

#if UNITY_EDITOR
    [Header("Debug")]
    [SerializeField] private bool logParameters = false;
#endif

    // ── Animator parameter hashes — computed once, zero string alloc per frame ──

    private static readonly int HashVelocityX   = Animator.StringToHash("VelocityX");
    private static readonly int HashVelocityZ   = Animator.StringToHash("VelocityZ");
    private static readonly int HashSpeed       = Animator.StringToHash("Speed");
    private static readonly int HashIsGrounded  = Animator.StringToHash("IsGrounded");
    private static readonly int HashIsCrouching = Animator.StringToHash("IsCrouching");
    private static readonly int HashIsSprinting = Animator.StringToHash("IsSprinting");
    private static readonly int HashIsJumping   = Animator.StringToHash("IsJumping");

    // ── Private state ─────────────────────────────────────────────────────

    private FirstPersonController _controller;

    // Smoothed velocity values fed into the blend tree
    private float _smoothVelocityX;
    private float _smoothVelocityZ;
    private float _smoothSpeed;

    // Damp velocities for SmoothDamp
    private float _velX;
    private float _velZ;
    private float _velSpeed;
    private float _jumpCooldown;

    // Cached state to detect changes without polling every frame
    private bool _isSprinting;
    private bool _isCrouching;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _controller = GetComponent<FirstPersonController>();

        // Auto-find animator on child mesh if not assigned
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (animator == null)
        {
            Debug.LogError("[PlayerAnimatorController] No Animator found. " +
                           "Assign it in the Inspector or add it to a child GameObject.");
            enabled = false;
            return;
        }

        // ── Wire FirstPersonController events ─────────────────────────────
        // Same pattern as InteractionManager wiring Drag/Examine/HeldItem —
        // event-driven, no polling for discrete state changes.

        _controller.OnPlayerJump   += OnJump;
        _controller.OnLand         += OnLand;
        _controller.OnCrouchStart  += OnCrouchStart;
        _controller.OnCrouchEnd    += OnCrouchEnd;
        _controller.OnSprintToggle += OnSprintToggle;
    }

    private void OnDestroy()
    {
        if (_controller == null) return;

        _controller.OnPlayerJump   -= OnJump;
        _controller.OnLand         -= OnLand;
        _controller.OnCrouchStart  -= OnCrouchStart;
        _controller.OnCrouchEnd    -= OnCrouchEnd;
        _controller.OnSprintToggle -= OnSprintToggle;
    }

    private void Update()
    {
        if (_jumpCooldown > 0f) _jumpCooldown -= Time.deltaTime;
        UpdateLocomotion();
        UpdateGrounded();

#if UNITY_EDITOR
        if (logParameters) LogParams();
#endif
    }

    // ══════════════════════════ Locomotion ════════════════════════════════

    private void UpdateLocomotion()
    {
        // Get world-space velocity from controller, convert to local space
        // so blend tree directions match the character's facing direction
        Vector3 worldVelocity = _controller.Velocity;
        Vector3 localVelocity = transform.InverseTransformDirection(worldVelocity);

        // Normalize to blend tree space:
        //   walk  = 0.5  (positions in blend tree)
        //   run   = 1.0
        //   sprint = 1.5
        float normalizedX = NormalizeVelocity(localVelocity.x);
        float normalizedZ = NormalizeVelocity(localVelocity.z);
        float speed       = _controller.CurrentSpeed;

        // Smooth all three — framerate-independent, no jitter
        _smoothVelocityX = Mathf.SmoothDamp(_smoothVelocityX, normalizedX, ref _velX,     velocityDampTime);
        _smoothVelocityZ = Mathf.SmoothDamp(_smoothVelocityZ, normalizedZ, ref _velZ,     velocityDampTime);
        _smoothSpeed     = Mathf.SmoothDamp(_smoothSpeed,     speed,       ref _velSpeed, speedDampTime);

        animator.SetFloat(HashVelocityX,  _smoothVelocityX);
        animator.SetFloat(HashVelocityZ,  _smoothVelocityZ);
        animator.SetFloat(HashSpeed,      _smoothSpeed);
    }

    private void UpdateGrounded()
    {
        animator.SetBool(HashIsGrounded, _controller.IsGrounded);
    }

    // ══════════════════════════ Event Handlers ════════════════════════════

    private void OnJump()
    {
        if (_jumpCooldown > 0f) return;
        _jumpCooldown = 0.6f;
        animator.ResetTrigger(HashIsJumping); // clear any pending trigger first
        animator.SetTrigger(HashIsJumping);
    }

    private void OnLand()
    {
        // Trigger auto-resets — nothing to do here
        // Landing is handled by IsGrounded bool in UpdateGrounded()
    }

    private void OnCrouchStart()
    {
        _isCrouching = true;
        animator.SetBool(HashIsCrouching, true);
    }

    private void OnCrouchEnd()
    {
        _isCrouching = false;
        animator.SetBool(HashIsCrouching, false);
    }

    private void OnSprintToggle(bool sprinting)
    {
        _isSprinting = sprinting;
        animator.SetBool(HashIsSprinting, sprinting);
    }

    // ══════════════════════════ Helpers ═══════════════════════════════════

    /// <summary>
    /// Maps a world velocity component to blend tree space:
    ///   0          → 0     (idle)
    ///   walkSpeed  → ±0.5  (walk positions in blend tree)
    ///   runSpeed   → ±1.0  (run positions)
    ///   beyond run → ±1.5  (sprint positions)
    /// </summary>
    private float NormalizeVelocity(float v)
    {
        if (Mathf.Abs(v) < 0.01f) return 0f;

        float sign = Mathf.Sign(v);
        float abs  = Mathf.Abs(v);

        if (abs <= walkSpeedThreshold)
            return sign * Mathf.InverseLerp(0f, walkSpeedThreshold, abs) * 0.5f;

        if (abs <= runSpeedThreshold)
            return sign * Mathf.Lerp(0.5f, 1f, Mathf.InverseLerp(walkSpeedThreshold, runSpeedThreshold, abs));

        // Sprint range — clamp at 1.5 (sprint position in blend tree)
        return sign * Mathf.Clamp(Mathf.Lerp(1f, 1.5f, Mathf.InverseLerp(runSpeedThreshold, runSpeedThreshold * 1.2f, abs)), 1f, 1.5f);
    }

#if UNITY_EDITOR
    private void LogParams()
    {
        Debug.Log($"[AnimCtrl] VelX={_smoothVelocityX:F2} VelZ={_smoothVelocityZ:F2} " +
                  $"Speed={_smoothSpeed:F2} Grounded={_controller.IsGrounded} " +
                  $"Crouch={_isCrouching} Sprint={_isSprinting}");
    }
#endif
}
