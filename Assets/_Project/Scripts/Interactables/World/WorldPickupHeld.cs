using UnityEngine;

/// <summary>
/// Attach to any physics object the player can pick up and carry in hand.
/// This component holds only per-object data — all the player-side logic
/// (hold point, bob, throw, drop) lives in HeldItemController on the player.
///
/// Mirrors WorldExaminable exactly:
///   WorldExaminable  →  per-object examine data  →  ExamineController does the work
///   WorldPickupHeld  →  per-object hold data      →  HeldItemController does the work
///
/// Per-object customisation:
///   • holdOffset          — nudge this specific item's position in hand
///   • holdRotationEuler   — orient the item correctly without touching the model
///   • dropOnReInteract    — left-click again to drop (disable for key items)
///
/// Virtuals OnPickedUp / OnDropped / OnThrown — override in subclasses
/// for per-item sounds, effects, state changes, etc.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class WorldPickupHeld : MonoBehaviour, IInteractable
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Hold Offset (per-object fine-tuning)")]
    [Tooltip("Local position offset applied on top of the player's hold point. " +
             "Use to nudge this specific item without moving the shared hold point.")]
    [SerializeField] private Vector3 holdOffset = Vector3.zero;

    [Tooltip("Local rotation applied when held — orient the object correctly " +
             "without rotating your model.")]
    [SerializeField] private Vector3 holdRotationEuler = Vector3.zero;

    [Header("Behaviour")]
    [Tooltip("Allow the player to drop by left-clicking again while holding.")]
    [SerializeField] private bool dropOnReInteract = true;

    [Header("Prompts")]
    [SerializeField] private string pickupPrompt = "Pick Up";
    [SerializeField] private string dropPrompt   = "Drop";

    // ── Properties (read by HeldItemController) ───────────────────────────

    public Vector3 HoldOffset        => holdOffset;
    public Vector3 HoldRotationEuler => holdRotationEuler;

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt
    {
        get
        {
            if (HeldItemController.CurrentHeldObject == gameObject && dropOnReInteract)
                return dropPrompt;
            return pickupPrompt;
        }
    }

    public bool CanInteract(InteractionContext ctx)
    {
        if (ctx.HeldItem != null && ctx.HeldItem.HeldObject == gameObject)
            return dropOnReInteract;

        // Block pickup if inventory is full
        return ctx.HeldItem == null || !ctx.HeldItem.IsFull;
    }

    public void OnInteract(InteractionContext ctx)
    {
        // Drop on re-interact
        if (ctx.HeldItem != null && ctx.HeldItem.HeldObject == gameObject && dropOnReInteract)
        {
            ctx.HeldItem.Drop();
            return;
        }

        ctx.HeldItem?.Pickup(gameObject);
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    // ── Virtuals ──────────────────────────────────────────────────────────

    /// <summary>Called by HeldItemController the moment this object is picked up.</summary>
    public virtual void OnPickedUp() { }

    /// <summary>Called by HeldItemController when this object is dropped.</summary>
    public virtual void OnDropped() { }

    /// <summary>Called by HeldItemController when this object is thrown.</summary>
    public virtual void OnThrown() { }

}
