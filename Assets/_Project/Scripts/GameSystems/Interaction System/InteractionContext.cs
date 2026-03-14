using UnityEngine;

/// <summary>
/// Snapshot of everything relevant at the moment of an interaction.
/// Passed into every IInteractable call so objects never need to search
/// for systems themselves.
///
/// Implemented as a readonly struct — zero heap allocation per interaction.
/// All fields are references or value types so copies are cheap.
///
/// To expose a new system to all interactables (inventory, sanity, audio…)
/// just add a field here — every IInteractable gets it automatically.
/// </summary>
public readonly struct InteractionContext
{
    // ── Who is interacting ────────────────────────────────────────────────

    /// <summary>The player root GameObject.</summary>
    public readonly GameObject Player;

    /// <summary>First-person movement controller on the player.</summary>
    public readonly FirstPersonController Controller;

    /// <summary>The camera that performed the raycast.</summary>
    public readonly Camera PlayerCamera;

    // ── Where the ray hit ─────────────────────────────────────────────────

    /// <summary>Full raycast hit data — world position, normal, collider…</summary>
    public readonly RaycastHit HitInfo;

    /// <summary>Convenience: world-space point where the ray hit.</summary>
    public Vector3 HitPoint => HitInfo.point;

    /// <summary>Convenience: distance from camera to hit.</summary>
    public float Distance => HitInfo.distance;

    // ── System references ─────────────────────────────────────────────────

    /// <summary>The interaction manager — lock input, query focus, etc.</summary>
    public readonly InteractionManager Manager;

    /// <summary>Drag controller — for objects that should become draggable.</summary>
    public readonly DragController Dragger;

    /// <summary>Examine controller — for objects that enter examine mode.</summary>
    public readonly ExamineController Examiner;

    /// <summary>
    /// The player's HeldItemController — manages what's currently held in hand.
    /// Check IsHolding / HeldObject, or call Pickup() / Drop() / Throw() on it.
    ///   public bool CanInteract(InteractionContext ctx) => !ctx.HeldItem.IsHolding;
    /// </summary>
    public readonly HeldItemController HeldItem;

    /// <summary>
    /// The inventory system — for objects that should be collected.
    /// Null-safe: WorldPickupInventory checks InventorySystem.Instance directly,
    /// but this reference lets any IInteractable query or modify the inventory.
    ///   if (ctx.Inventory.Has("key_basement")) door.Unlock();
    /// </summary>
    public readonly InventorySystem Inventory;

    // ── Constructor ───────────────────────────────────────────────────────

    public InteractionContext(
        GameObject            player,
        FirstPersonController controller,
        Camera                playerCamera,
        RaycastHit            hitInfo,
        InteractionManager    manager,
        DragController        dragger,
        ExamineController     examiner,
        HeldItemController    heldItem,
        InventorySystem       inventory)
    {
        Player       = player;
        Controller   = controller;
        PlayerCamera = playerCamera;
        HitInfo      = hitInfo;
        Manager      = manager;
        Dragger      = dragger;
        Examiner     = examiner;
        HeldItem     = heldItem;
        Inventory    = inventory;
    }
}
