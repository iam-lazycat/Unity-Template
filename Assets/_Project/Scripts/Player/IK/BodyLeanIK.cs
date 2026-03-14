using UnityEngine;

[DefaultExecutionOrder(10001)]
[RequireComponent(typeof(Animator))]
public class BodyLeanIK : MonoBehaviour
{
    [Header("References")]
    public FirstPersonCamera     fpsCamera;
    public FirstPersonController fpsController;

    [Header("Lean Angles")]
    public float maxForwardLean   = 38f;
    public float maxBackwardLean  = 14f;
    public float maxLookDownAngle = -75f;
    public float maxLookUpAngle   = 55f;
    public float deadZone         = 5f;

    [Header("Bone Distribution")]
    [Range(0f, 1f)] public float spineWeight      = 0.20f;
    [Range(0f, 1f)] public float chestWeight      = 0.45f;
    [Range(0f, 1f)] public float upperChestWeight = 0.35f;

    [Header("Smoothing")]
    public float leanSmoothSpeed  = 12f;
    public float weightBlendSpeed = 6f;

    [Header("Animation Blend-Out")]
    public float fadeStartSpeed  = 3.5f;
    public float fadeEndSpeed    = 5.5f;
    public bool  disableOnSprint = true;
    public bool  disableInAir    = true;

    [Header("Master")]
    [Range(0f, 1f)] public float masterWeight = 1f;

    private Animator   _anim;
    private Transform  _spine, _chest, _upperChest;
    private float      _smoothLean;
    private float      _currentWeight;

    private void Start()
    {
        _anim       = GetComponent<Animator>();
        _spine      = _anim.GetBoneTransform(HumanBodyBones.Spine);
        _chest      = _anim.GetBoneTransform(HumanBodyBones.Chest);
        _upperChest = _anim.GetBoneTransform(HumanBodyBones.UpperChest);

        if (_upperChest == null)
        {
            chestWeight += upperChestWeight * 0.6f;
            spineWeight += upperChestWeight * 0.4f;
            upperChestWeight = 0f;
        }
    }

    private void LateUpdate()
    {
        if (fpsCamera == null || masterWeight < 0.001f) return;

        float dt = Time.deltaTime;

        float targetWeight = ComputeTargetWeight();
        _currentWeight = Mathf.Lerp(_currentWeight, targetWeight, dt * weightBlendSpeed);

        if (_currentWeight < 0.001f)
        {
            _smoothLean = Mathf.Lerp(_smoothLean, 0f, dt * leanSmoothSpeed);
            return;
        }

        float pitch = fpsCamera.Pitch;

        float targetLean = 0f;
        if (pitch < -deadZone)
        {
            float t = Mathf.InverseLerp(-deadZone, maxLookDownAngle, pitch);
            targetLean = -Mathf.SmoothStep(0f, 1f, t) * maxBackwardLean;
        }
        else if (pitch > deadZone)
        {
            float t = Mathf.InverseLerp(deadZone, maxLookUpAngle, pitch);
            targetLean = Mathf.SmoothStep(0f, 1f, t) * maxForwardLean;
        }

        _smoothLean = Mathf.Lerp(_smoothLean, targetLean, dt * leanSmoothSpeed);

        float finalLean = _smoothLean * _currentWeight * masterWeight;

        RotateBone(_spine,      finalLean * spineWeight);
        RotateBone(_chest,      finalLean * chestWeight);
        RotateBone(_upperChest, finalLean * upperChestWeight);
    }

    private float ComputeTargetWeight()
    {
        if (fpsController == null) return 1f;
        if (disableInAir   && !fpsController.IsGrounded)  return 0f;
        if (disableOnSprint && fpsController.IsSprinting) return 0f;

        return Mathf.Clamp01(Mathf.InverseLerp(fadeEndSpeed, fadeStartSpeed, fpsController.CurrentSpeed));
    }

    private void RotateBone(Transform bone, float degrees)
    {
        if (bone == null || Mathf.Abs(degrees) < 0.001f) return;
        bone.localRotation *= Quaternion.AngleAxis(degrees, Vector3.right);
    }

    public void SetMasterWeight(float w) => masterWeight = Mathf.Clamp01(w);
    public void SnapReset() { _smoothLean = 0f; _currentWeight = 0f; }
}
