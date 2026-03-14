using UnityEngine;

/// <summary>
/// A choice option — left (Q) or right (E).
/// </summary>
[System.Serializable]
public class DialogChoice
{
    [Tooltip("Text shown on the choice UI element.")]
    public string label = "...";

    [Tooltip("Sequence to play when selected. Null = end current sequence.")]
    public DialogSequence nextSequence;
}

/// <summary>
/// One unit of dialog — speaker, text, audio, advance behaviour, optional choices.
///
/// Choices: tick useChoices and fill choiceLeft / choiceRight.
///   Q = left, E = right. AdvanceMode is ignored when useChoices is on.
/// </summary>
[System.Serializable]
public class DialogLine
{
    // ── Speaker ───────────────────────────────────────────────────────────

    [Tooltip("Who is speaking. Null = narrator / no speaker shown.")]
    public DialogSpeaker speaker;

    // ── Content ───────────────────────────────────────────────────────────

    [Tooltip("Dialog text. Supports Unity rich text tags.")]
    [TextArea(2, 6)]
    public string text = "";

    [Tooltip("Optional audio clip played when this line starts.")]
    public AudioClip audioClip;

    // ── Advance ───────────────────────────────────────────────────────────

    public enum AdvanceMode { WaitForInput, AutoAdvance }

    [Tooltip("WaitForInput: player presses advance key.\nAutoAdvance: moves on after autoDelay seconds.\nIgnored when useChoices is on.")]
    public AdvanceMode advanceMode = AdvanceMode.WaitForInput;

    [Tooltip("Seconds before auto-advancing. Only used when AdvanceMode = AutoAdvance.")]
    public float autoDelay = 2f;

    // ── Typewriter ────────────────────────────────────────────────────────

    [Tooltip("Characters per second. 0 = instant reveal.")]
    public float typewriterSpeed = 40f;

    // ── Choices ───────────────────────────────────────────────────────────

    [Header("Choices (Q = Left  |  E = Right)")]
    [Tooltip("Tick to show both choice slots. Player presses Q or E to pick.")]
    public bool useChoices = false;

    [Tooltip("Left choice — Q key.")]
    public DialogChoice choiceLeft  = new DialogChoice { label = "Option A" };

    [Tooltip("Right choice — E key.")]
    public DialogChoice choiceRight = new DialogChoice { label = "Option B" };

    // Simple bool read — no null check, no allocation
    public bool HasChoices => useChoices;
}
