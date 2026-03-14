using UnityEngine;

/// <summary>
/// ScriptableObject defining a speaker's identity and visual style.
/// Create one per character: Right-click → Create → Dialog / Speaker
/// </summary>
[CreateAssetMenu(menuName = "Dialog/Speaker", fileName = "NewSpeaker")]
public class DialogSpeaker : ScriptableObject
{
    [Header("Identity")]
    [Tooltip("Display name shown in the HUD. Leave blank to hide the name bar.")]
    public string displayName = "Unknown";

    [Tooltip("Colour used for the speaker's name label.")]
    public Color nameColor = Color.white;

    [Tooltip("Optional portrait sprite. Null = hide portrait slot.")]
    public Sprite portrait;

    [Header("Text Style")]
    [Tooltip("Render this speaker's lines in italic (good for internal monologue).")]
    public bool italic = false;

    [Tooltip("Hide the name bar even if displayName is set (good for narrator lines).")]
    public bool hideName = false;

    // ── Cached helper ─────────────────────────────────────────────────────

    // Pre-computed once when the asset is loaded so HUD doesn't repeat
    // the null + string.IsNullOrEmpty check every single line.
    // Unity calls OnEnable on ScriptableObjects when they're loaded into memory.
    [System.NonSerialized] public bool ShouldShowName;
    [System.NonSerialized] public bool HasPortrait;

    private void OnEnable()
    {
        ShouldShowName = !hideName && !string.IsNullOrEmpty(displayName);
        HasPortrait    = portrait != null;
    }

    // If the portrait is changed at runtime, call this to refresh the cache.
    public void RefreshCache()
    {
        ShouldShowName = !hideName && !string.IsNullOrEmpty(displayName);
        HasPortrait    = portrait != null;
    }
}
