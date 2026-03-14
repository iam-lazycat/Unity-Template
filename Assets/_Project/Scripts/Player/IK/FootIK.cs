using UnityEngine;

/// <summary>
/// AAA-quality Foot IK system using Unity's built-in Animator IK pipeline.
/// Handles terrain adaptation, body height correction, knee pole stability,
/// and smooth weight blending. Requires a Humanoid rig with IK Pass enabled
/// on the Animator layer.
/// </summary>
[DefaultExecutionOrder(10000)]
[RequireComponent(typeof(Animator))]
public class FootIK : MonoBehaviour
{
    // ══════════════════════════════════════════════════════════════════════
    //  Inspector
    // ══════════════════════════════════════════════════════════════════════

    [Header("Raycast")]
    [Tooltip("Origin height above the foot bone for the downward ray.")]
    public float rayOriginHeight   = 0.6f;
    [Tooltip("How far below the origin the ray travels.")]
    public float rayDistance       = 1.2f;
    [Tooltip("Extra vertical lift applied after the hit so the foot sits on top of geometry.")]
    public float footHeightOffset  = 0.05f;
    public LayerMask groundLayers  = ~0;

    [Header("Smoothing")]
    [Tooltip("Speed at which foot target position smooths toward the ground hit.")]
    public float footPositionSpeed = 18f;
    [Tooltip("Speed at which foot normal rotation smooths.")]
    public float footRotationSpeed = 14f;
    [Tooltip("Speed at which body height adjusts to terrain.")]
    public float bodyHeightSpeed   = 8f;

    [Header("Foot Rotation Limits")]
    [Tooltip("Minimum slope angle (degrees) before foot rotation is applied.")]
    public float minSlopeAngle    = 4f;
    [Tooltip("Maximum foot tilt to prevent unnatural extreme angles.")]
    public float maxFootTiltAngle = 40f;

    [Header("IK Weight Blending")]
    [Range(0f, 1f)]
    public float masterIKWeight   = 1f;
    [Tooltip("Blend-in/out speed when grounded state changes.")]
    public float ikBlendSpeed     = 6f;
    [Tooltip("Speed above which IK begins to fade out (prevents jitter during fast movement).")]
    public float fadeOutSpeed     = 4f;
    [Tooltip("Speed at which IK is fully disabled.")]
    public float fullFadeSpeed    = 6f;

    [Header("Body Height")]
    [Tooltip("Apply a vertical body offset so the character doesn't float on downhill slopes.")]
    public bool  adjustBodyHeight = true;
    [Tooltip("Maximum downward body correction in metres.")]
    public float maxBodyDrop      = 0.3f;

    [Header("Knee Pole Vectors")]
    [Tooltip("World-space offset added to the midpoint of thigh→foot to produce the knee pole target. " +
             "Positive Z = forward knee bend.")]
    public Vector3 leftKneePoleOffset  = new Vector3(-0.1f, 0f, 0.5f);
    public Vector3 rightKneePoleOffset = new Vector3( 0.1f, 0f, 0.5f);

    [Header("Animator Parameter Names")]
    public string paramIsGrounded  = "IsGrounded";
    public string paramSpeed       = "Speed";
    public string paramIsSprinting = "IsSprinting";

    [Header("Debug")]
    public bool drawDebugRays = true;

    // ══════════════════════════════════════════════════════════════════════
    //  Private state
    // ══════════════════════════════════════════════════════════════════════

    private Animator _anim;
    private FirstPersonController _controller;


    // Cached parameter hashes
    private int _hashGrounded, _hashSpeed, _hashSprinting;

    // Per-foot smooth data
    private struct FootData
    {
        public Vector3    smoothPos;      // smoothed world position of the IK goal
        public Quaternion smoothRot;      // smoothed foot rotation
        public Quaternion rotOffset;      // accumulated normal-derived rotation offset
        public bool       hadHit;         // was there a ground hit last frame?
    }

    private FootData _left, _right;

    // Smooth body Y offset
    private float _smoothBodyOffset;

    // Current blended IK weight (0-1)
    private float _currentWeight;

    // Body reference for height adjustment
    private Transform _hips;

    // ══════════════════════════════════════════════════════════════════════
    //  Unity lifecycle
    // ══════════════════════════════════════════════════════════════════════

    void Start()
    {
        _anim = GetComponent<Animator>();
        _controller = GetComponentInParent<FirstPersonController>();


        _hashGrounded = Animator.StringToHash(paramIsGrounded);
        _hashSpeed     = Animator.StringToHash(paramSpeed);
        _hashSprinting = Animator.StringToHash(paramIsSprinting);

        _hips = _anim.GetBoneTransform(HumanBodyBones.Hips);

        // Initialise foot positions so there is no pop on the first frame
        Transform lf = _anim.GetBoneTransform(HumanBodyBones.LeftFoot);
        Transform rf = _anim.GetBoneTransform(HumanBodyBones.RightFoot);

        if (lf != null) { _left.smoothPos  = lf.position; _left.smoothRot  = lf.rotation; }
        if (rf != null) { _right.smoothPos = rf.position; _right.smoothRot = rf.rotation; }

        _left.rotOffset  = Quaternion.identity;
        _right.rotOffset = Quaternion.identity;
    }

    void Update()
    {
        // ── Compute desired IK weight based on animator state ──────────────
        bool  isGrounded  = _anim.GetBool(_hashGrounded);
        bool  isSprinting = _anim.GetBool(_hashSprinting);
        float speed       = _anim.GetFloat(_hashSpeed);

        float target = 0f;
        bool isCrouching = _controller != null && _controller.IsCrouching;
        if (isGrounded && !isSprinting)
        {
            float weightMultiplier = isCrouching ? 0.6f : 1f;
            target = masterIKWeight * weightMultiplier *
                     Mathf.Clamp01(Mathf.InverseLerp(fullFadeSpeed, fadeOutSpeed, speed));
        }


        _currentWeight = Mathf.Lerp(_currentWeight, target, Time.deltaTime * ikBlendSpeed);
    }

    /// <summary>
    /// Unity calls this AFTER the animator has computed its pose for this frame,
    /// giving us clean bone positions to read before we override them.
    /// ⚠ Requires "IK Pass" to be ticked on the Animator layer.
    /// </summary>
    void OnAnimatorIK(int layerIndex)
    {
        if (_currentWeight < 0.001f)
        {
            // Zero out weights cleanly so Unity resets to animated pose
            _anim.SetIKPositionWeight(AvatarIKGoal.LeftFoot,  0f);
            _anim.SetIKRotationWeight(AvatarIKGoal.LeftFoot,  0f);
            _anim.SetIKPositionWeight(AvatarIKGoal.RightFoot, 0f);
            _anim.SetIKRotationWeight(AvatarIKGoal.RightFoot, 0f);
            return;
        }

        // ── Sample ground under each foot ─────────────────────────────────
        bool leftHit  = SampleGround(AvatarIKGoal.LeftFoot,  leftKneePoleOffset,  ref _left);
        bool rightHit = SampleGround(AvatarIKGoal.RightFoot, rightKneePoleOffset, ref _right);

        // ── Optional body height correction ───────────────────────────────
        if (adjustBodyHeight && _hips != null)
            ApplyBodyHeightCorrection(leftHit, rightHit);

        // ── Apply IK goals ────────────────────────────────────────────────
        ApplyFootIK(AvatarIKGoal.LeftFoot,  ref _left);
        ApplyFootIK(AvatarIKGoal.RightFoot, ref _right);

        // ── Knee hints (crucial for stable knees when standing still) ──────
        ApplyKneeHint(AvatarIKHint.LeftKnee,  AvatarIKGoal.LeftFoot,  leftKneePoleOffset);
        ApplyKneeHint(AvatarIKHint.RightKnee, AvatarIKGoal.RightFoot, rightKneePoleOffset);
    }

    // ══════════════════════════════════════════════════════════════════════
    //  Core helpers
    // ══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Fires a ray under the foot, smooths position and rotation, and stores
    /// the results in <paramref name="data"/>. Returns true when the ray hit.
    /// </summary>
    bool SampleGround(AvatarIKGoal goal, Vector3 kneePoleOffset, ref FootData data)
    {
        // Get the foot position AFTER the animator has computed its pose
        Vector3 animFootPos = _anim.GetIKPosition(goal);
        float crouchFactor = (_controller != null && _controller.IsCrouching) ? 0.5f : 1f;
        Ray ray = new Ray(animFootPos + Vector3.up * (rayOriginHeight * crouchFactor), Vector3.down);

        bool hit        = false;
        Vector3 targetPos  = animFootPos;
        Vector3 groundNorm = Vector3.up;

        if (Physics.Raycast(ray, out RaycastHit hitInfo,
                            rayDistance + rayOriginHeight, groundLayers,
                            QueryTriggerInteraction.Ignore))
        {
            targetPos  = hitInfo.point + Vector3.up * footHeightOffset;
            groundNorm = hitInfo.normal;
            hit        = true;

            if (drawDebugRays)
            {
                Debug.DrawRay(hitInfo.point, hitInfo.normal * 0.25f, Color.red);
                Debug.DrawLine(hitInfo.point, targetPos, Color.yellow);
            }
        }

        if (drawDebugRays)
            Debug.DrawRay(ray.origin, ray.direction * (rayDistance + rayOriginHeight), Color.green);

        // Smooth position
        float posDt = Time.deltaTime * footPositionSpeed;
        data.smoothPos = Vector3.Lerp(data.smoothPos, targetPos, posDt);

        // Smooth rotation offset from terrain normal
        UpdateFootRotationOffset(groundNorm, hit, ref data);

        data.hadHit = hit;
        return hit;
    }

    /// <summary>
    /// Computes and smooths the foot rotation offset driven by the terrain normal.
    /// </summary>
    void UpdateFootRotationOffset(Vector3 groundNormal, bool hit, ref FootData data)
    {
        float rotDt = Time.deltaTime * footRotationSpeed;

        if (hit)
        {
            float slopeAngle = Vector3.Angle(Vector3.up, groundNormal);

            if (slopeAngle >= minSlopeAngle)
            {
                Quaternion slopeRot = Quaternion.FromToRotation(Vector3.up, groundNormal);

                // Clamp to max tilt so we never get crazy foot angles
                float angle = Quaternion.Angle(Quaternion.identity, slopeRot);
                if (angle > maxFootTiltAngle)
                    slopeRot = Quaternion.Slerp(Quaternion.identity, slopeRot, maxFootTiltAngle / angle);

                data.rotOffset = Quaternion.Slerp(data.rotOffset, slopeRot, rotDt);
            }
            else
            {
                // Flat ground — blend back to no offset
                data.rotOffset = Quaternion.Slerp(data.rotOffset, Quaternion.identity, rotDt);
            }
        }
        else
        {
            // Foot in the air — quickly release the rotation offset
            data.rotOffset = Quaternion.Slerp(data.rotOffset, Quaternion.identity, rotDt * 2f);
        }
    }

    /// <summary>
    /// Sets IK position/rotation weights and goals on the Animator.
    /// </summary>
    void ApplyFootIK(AvatarIKGoal goal, ref FootData data)
    {
        _anim.SetIKPositionWeight(goal, _currentWeight);
        _anim.SetIKRotationWeight(goal, _currentWeight);
        _anim.SetIKPosition(goal, data.smoothPos);

        // Apply rotation: start from the animated foot rotation and layer the slope offset
        Quaternion animRot  = _anim.GetIKRotation(goal);
        Quaternion finalRot = data.rotOffset * animRot;
        _anim.SetIKRotation(goal, finalRot);
    }

    /// <summary>
    /// Sets the knee hint so the knee bends forward (or in whatever direction
    /// the offset specifies) rather than collapsing inward/outward.
    /// The hint is placed relative to the character's local space so it
    /// rotates correctly when the character turns.
    /// </summary>
    void ApplyKneeHint(AvatarIKHint hint, AvatarIKGoal footGoal, Vector3 localOffset)
    {
        Vector3 footPos  = _anim.GetIKPosition(footGoal);
        Transform thigh  = hint == AvatarIKHint.LeftKnee
            ? _anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg)
            : _anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);

        if (thigh == null) return;

        // Midpoint between thigh and foot goal, then offset in local space
        Vector3 midpoint  = (thigh.position + footPos) * 0.5f;
        Vector3 worldOffset = transform.TransformDirection(localOffset);
        Vector3 hintPos   = midpoint + worldOffset;

        _anim.SetIKHintPositionWeight(hint, _currentWeight);
        _anim.SetIKHintPosition(hint, hintPos);

        if (drawDebugRays)
            Debug.DrawLine(midpoint, hintPos, Color.cyan);
    }

    /// <summary>
    /// Lowers the character's hips so neither foot floats above its IK target
    /// on downhill/uneven terrain.
    /// </summary>
    void ApplyBodyHeightCorrection(bool leftHit, bool rightHit)
    {
        if (!leftHit && !rightHit) return;

        // Find the lowest foot target relative to the current hips Y
        float hipsY = _hips.position.y;

        float leftDelta  = leftHit  ? (_left.smoothPos.y  - (_anim.GetIKPosition(AvatarIKGoal.LeftFoot).y))  : 0f;
        float rightDelta = rightHit ? (_right.smoothPos.y - (_anim.GetIKPosition(AvatarIKGoal.RightFoot).y)) : 0f;

        // We only want to DROP the body (not lift it) to keep the feel natural
        float lowestDelta = Mathf.Min(leftDelta, rightDelta);
        float clampedDrop = Mathf.Clamp(lowestDelta, -maxBodyDrop, 0f);

        _smoothBodyOffset = Mathf.Lerp(_smoothBodyOffset, clampedDrop, Time.deltaTime * bodyHeightSpeed);

        Vector3 hipsPos = _hips.position;
        hipsPos.y += _smoothBodyOffset;
        _hips.position = hipsPos;
    }
}
