using UnityEngine;

/// <summary>
/// Attach to any object the player should be able to examine directly.
/// Also used by WorldDraggable to opt-in to the drag → examine transition.
///
/// Per-object customisation:
///   • Locked rotation axes  — restrict which axes the player can rotate on
///   • Start rotation        — object snaps to a specific rotation when examine begins
/// </summary>
public class WorldExaminable : MonoBehaviour, IInteractable
{
    [Header("Examine Text (optional)")]
    [SerializeField] private string examineTitle;
    [TextArea(3, 10)]
    [SerializeField] private string examineBody;

    [Header("Rotation Constraints")]
    [Tooltip("Untick to block rotation on that axis.")]
    [SerializeField] private bool allowRotateX = true;
    [SerializeField] private bool allowRotateY = true;
    [SerializeField] private bool allowRotateZ = false;

    [Header("Start Rotation")]
    [Tooltip("If true, snaps to the rotation below when examine begins instead of keeping the current world rotation.")]
    [SerializeField] private bool    overrideStartRotation = false;
    [SerializeField] private Vector3 startRotationEuler    = Vector3.zero;

    // Fix 9: baked once in Awake (and OnValidate in editor) — was recomputed on every property access
    private Quaternion _startRotationBaked;

    // ── Properties (read by ExamineController) ────────────────────────────

    public bool HasText        => !string.IsNullOrEmpty(examineTitle) || !string.IsNullOrEmpty(examineBody);
    public string ExamineTitle => examineTitle;
    public string ExamineBody  => examineBody;

    public bool AllowRotateX => allowRotateX;
    public bool AllowRotateY => allowRotateY;
    public bool AllowRotateZ => allowRotateZ;

    public bool       OverrideStartRotation => overrideStartRotation;
    public Quaternion StartRotation         => _startRotationBaked; // Fix 9: pre-baked

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake() => _startRotationBaked = Quaternion.Euler(startRotationEuler);

#if UNITY_EDITOR
    // Keeps the baked value in sync when the inspector field is changed
    private void OnValidate() => _startRotationBaked = Quaternion.Euler(startRotationEuler);
#endif

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt => "";

    public bool CanInteract(InteractionContext ctx) => !ctx.Examiner.IsExamining;

    public void OnInteract(InteractionContext ctx)
    {
        ctx.Examiner.StartExamine(gameObject, fromDrag: false);
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }
}
