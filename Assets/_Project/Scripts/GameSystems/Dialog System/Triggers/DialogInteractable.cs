using UnityEngine;

/// <summary>
/// Triggers a DialogSequence when the player interacts with this GameObject.
/// Implements IInteractable — plugs into InteractionManager with zero changes.
///
/// Setup:
///   1. Add to any GameObject that should trigger dialog.
///   2. Assign the sequence in the Inspector.
///   3. Ensure the GameObject has a Collider on the InteractionManager's layer.
/// </summary>
[AddComponentMenu("Dialog/Dialog Interactable")]
public class DialogInteractable : MonoBehaviour, IInteractable
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Sequence")]
    [SerializeField] private DialogSequence sequence;

    [Header("Prompt")]
    [SerializeField] private string interactionPrompt = "Examine";

    [Tooltip("Prompt after sequence played (only if onlyPlayOnce is true and this isn't empty).")]
    [SerializeField] private string usedPrompt = "";

    [Header("Behaviour")]
    [SerializeField] private bool onlyPlayOnce      = false;
    [SerializeField] private bool blockIfDialogActive = true;

    // ── State ─────────────────────────────────────────────────────────────

    private bool _hasPlayed;

    // Cached so InteractionPrompt getter is a single field read — no branching,
    // no string.IsNullOrEmpty every frame the player looks at this object.
    private string _activePrompt;
    private bool   _hasUsedPrompt;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _hasUsedPrompt = !string.IsNullOrEmpty(usedPrompt);
        _activePrompt  = interactionPrompt;
    }

    // ── IInteractable ─────────────────────────────────────────────────────

    // Called every frame by InteractionManager raycast — must be allocation-free
    public string InteractionPrompt => _activePrompt;

    public bool CanInteract(InteractionContext ctx)
    {
        if (sequence == null)                                          return false;
        if (onlyPlayOnce && _hasPlayed)                               return false;
        if (blockIfDialogActive && DialogManager.Instance != null
                                && DialogManager.Instance.IsPlaying)  return false;
        return true;
    }

    public void OnInteract(InteractionContext ctx)
    {
        if (!CanInteract(ctx)) return;

        _hasPlayed = true;

        // Swap cached prompt after first play (no branching in the getter)
        if (onlyPlayOnce && _hasUsedPrompt)
            _activePrompt = usedPrompt;

        DialogManager.Instance?.Play(sequence);
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>Reset so the sequence can trigger again.</summary>
    public void ResetInteraction()
    {
        _hasPlayed    = false;
        _activePrompt = interactionPrompt;
    }

    /// <summary>Swap the sequence at runtime.</summary>
    public void SetSequence(DialogSequence newSequence) => sequence = newSequence;
}
