/// <summary>
/// Every interactive object in the game implements this interface.
/// To make something interactable — door, drawer, item, computer — just
/// attach a MonoBehaviour that implements IInteractable. No changes
/// needed anywhere else in the system.
/// </summary>
public interface IInteractable
{
    /// <summary>
    /// Text shown in the crosshair/prompt UI.
    /// e.g. "Open", "Pick Up", "Examine", "Use Computer"
    /// </summary>
    string InteractionPrompt { get; }

    /// <summary>
    /// Return false to block interaction (locked door, already picked up, etc.)
    /// The manager checks this before dispatching anything.
    /// </summary>
    bool CanInteract(InteractionContext ctx);

    /// <summary>Player left-clicked while looking at this object.</summary>
    void OnInteract(InteractionContext ctx);

    /// <summary>Player right-clicked while this object is focused or active.</summary>
    void OnSecondaryInteract(InteractionContext ctx);

    /// <summary>Player's crosshair entered this object.</summary>
    void OnFocusEnter(InteractionContext ctx);

    /// <summary>Player's crosshair left this object or walked out of range.</summary>
    void OnFocusExit(InteractionContext ctx);
}
