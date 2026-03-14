using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// ScriptableObject holding an ordered list of DialogLines.
/// Hand this to DialogManager.Play().
///
/// Create: Right-click in Project → Create → Dialog / Sequence
/// </summary>
[CreateAssetMenu(menuName = "Dialog/Sequence", fileName = "NewDialogSequence")]
public class DialogSequence : ScriptableObject
{
    [Header("Lines")]
    public List<DialogLine> lines = new List<DialogLine>();

    [Header("Player Lock")]
    [Tooltip("Disable player movement while this sequence plays.")]
    public bool lockMovement = false;

    [Tooltip("Disable mouse look while this sequence plays.")]
    public bool lockLook = false;

    [Header("Auto-Chain")]
    [Tooltip("Sequence to play automatically when this one ends. Null = stop.")]
    public DialogSequence nextSequence;

    [Header("Meta")]
    [Tooltip("Designer note — not used at runtime.")]
    [TextArea(1, 3)]
    public string editorNote;

    // ── Cached helpers ────────────────────────────────────────────────────

    // Count cached so DialogManager doesn't call .Count on the list repeatedly
    [System.NonSerialized] public int LineCount;

    private void OnEnable()
    {
        LineCount = lines != null ? lines.Count : 0;
    }

    // Call this if you modify the lines list at runtime
    public void RefreshCache() => LineCount = lines != null ? lines.Count : 0;
}
