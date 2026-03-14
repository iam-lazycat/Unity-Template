using UnityEngine;

[CreateAssetMenu(fileName = "MovementSettings", menuName = "The Mela/Movement Settings")]
public class MovementSettings : ScriptableObject
{
    [Header("Movement Speeds")]
    [Tooltip("Normal walking speed")]
    public float walkSpeed = 3.5f;
    
    [Tooltip("Running/sprinting speed")]
    public float runSpeed = 6f;
    
    [Tooltip("Crouched movement speed")]
    public float crouchSpeed = 2f;
    
    [Header("Jump Settings")]
    [Tooltip("Force applied when jumping")]
    public float jumpForce = 5f;
    
    [Tooltip("Gravity multiplier")]
    public float gravity = 20f;
    
    [Tooltip("Air control percentage (0-1). 0.3 = 30% of ground control")]
    [Range(0f, 1f)]
    public float airControl = 0.3f;

    [Header("Coyote Time")]
    [Tooltip("Allow jumping for a short window after walking off a ledge.")]
    public bool enableCoyoteTime = true;
    [Tooltip("Seconds after leaving ground where a jump is still allowed.")]
    public float coyoteTime = 0.12f;

    [Header("Jump Buffer")]
    [Tooltip("Remember a jump press for a short window before landing.")]
    public bool enableJumpBuffer = true;
    [Tooltip("Seconds before landing that a jump press is remembered.")]
    public float jumpBufferTime = 0.15f;
    
    [Header("Crouch Settings")]
    [Tooltip("Standing height of character controller")]
    public float standingHeight = 2f;
    
    [Tooltip("Crouched height of character controller")]
    public float crouchHeight = 1f;
    
    [Tooltip("Speed of crouch transition")]
    public float crouchTransitionSpeed = 10f;
    
    [Header("Ground Detection")]
    [Tooltip("Radius for ground sphere cast")]
    public float groundCheckRadius = 0.3f;
    
    [Tooltip("Distance to check for ground")]
    public float groundCheckDistance = 0.2f;
    
    [Tooltip("Layers considered as ground")]
    public LayerMask groundMask = -1;
    
    [Header("Step Offset")]
    [Tooltip("Maximum height of obstacles to auto-step over")]
    public float stepOffset = 0.3f;
    
    [Header("Rigidbody Interaction")]
    [Tooltip("Force applied when pushing rigidbody objects")]
    public float pushPower = 2f;
    
    [Header("Movement Toggles")]
    [Tooltip("Enable/disable walking")]
    public bool canWalk = true;
    
    [Tooltip("Enable/disable running")]
    public bool canRun = true;
    
    [Tooltip("Enable/disable crouching")]
    public bool canCrouch = true;
    
    [Tooltip("Enable/disable jumping")]
    public bool canJump = true;
    
    [Tooltip("Enable/disable air control")]
    public bool enableAirControl = true;
    
    [Header("Input Mode")]
    [Tooltip("Sprint requires holding button (false = toggle sprint)")]
    public bool sprintHoldMode = false;
    
    [Tooltip("Crouch requires holding button (false = toggle crouch)")]
    public bool crouchHoldMode = false;
}
