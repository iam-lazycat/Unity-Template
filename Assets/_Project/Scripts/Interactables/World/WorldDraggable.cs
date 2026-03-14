using UnityEngine;

/// <summary>
/// Attach to any physics object the player can drag with left-click.
/// Add a WorldExaminable on the same GameObject to also allow examine mode.
///
/// The interaction context now passes the world-space hit point so
/// DragController can grab the object at exactly the clicked surface position
/// (Amnesia-style off-centre grab that causes natural pivoting).
///
/// Per-object customisation:
///   • Height offset — floats a levitating object higher or lower while held
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class WorldDraggable : MonoBehaviour, IInteractable
{
    [Header("Levitation Height Offset")]
    [Tooltip("Raise or lower a levitating object relative to cursor target. 0 = no offset.")]
    [SerializeField] private float heightOffset = 0f;

    // ── Properties (read by DragController) ──────────────────────────────

    public float HeightOffset => heightOffset;

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt => "";

    public bool CanInteract(InteractionContext ctx) => !ctx.Dragger.IsDragging;

    public void OnInteract(InteractionContext ctx)
    {
        // Pass the exact surface hit point so DragController grabs off-centre.
        ctx.Dragger.StartDrag(gameObject, ctx.Distance, ctx.HitPoint);
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    /// <summary>Hook for sounds, effects, etc. when the object is dropped.</summary>
    public virtual void OnDropped() { }
}
