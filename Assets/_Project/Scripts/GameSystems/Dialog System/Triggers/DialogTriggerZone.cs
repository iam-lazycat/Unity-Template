using UnityEngine;
using LazyCat;

/// <summary>
/// Plays a DialogSequence when the player enters a TriggerZone.
///
/// Setup:
///   Option A — Same GameObject: TriggerZone reference is found automatically.
///   Option B — Inspector wiring: leave triggerZone null, wire TriggerZone.OnEnter
///              directly to PlaySequence() in the Inspector.
/// </summary>
[AddComponentMenu("Dialog/Dialog Trigger Zone")]
public class DialogTriggerZone : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Sequence")]
    [SerializeField] private DialogSequence sequence;

    [Header("Trigger (auto-found on same GO if null)")]
    [SerializeField] private TriggerZone triggerZone;

    [Header("Behaviour")]
    [Tooltip("OnEnter: fires every time (subject to TriggerZone settings).\nOnFirstEnter: fires once only.")]
    [SerializeField] private TriggerEvent listenTo = TriggerEvent.OnFirstEnter;

    [Tooltip("Skip if DialogManager is already playing.")]
    [SerializeField] private bool skipIfDialogActive = true;

    // ── Types ─────────────────────────────────────────────────────────────

    public enum TriggerEvent { OnEnter, OnFirstEnter }

    // ── Cached reference ──────────────────────────────────────────────────

    // Cached in Start() (after all Awakes) so Instance is guaranteed to exist.
    // Avoids repeated null-conditional Instance lookups on every trigger fire.
    private DialogManager _manager;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (triggerZone == null)
            triggerZone = GetComponent<TriggerZone>();

        if (triggerZone == null) return;

        if (listenTo == TriggerEvent.OnEnter)
            triggerZone.OnEnter.AddListener(PlaySequence);
        else
            triggerZone.OnFirstEnter.AddListener(PlaySequence);
    }

    private void Start()
    {
        _manager = DialogManager.Instance;

        if (_manager == null)
            Debug.LogWarning("[DialogTriggerZone] DialogManager not found in scene.", this);
    }

    private void OnDestroy()
    {
        if (triggerZone == null) return;

        if (listenTo == TriggerEvent.OnEnter)
            triggerZone.OnEnter.RemoveListener(PlaySequence);
        else
            triggerZone.OnFirstEnter.RemoveListener(PlaySequence);
    }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>
    /// Plays the assigned sequence.
    /// Can also be wired to TriggerZone.OnEnter via the Inspector.
    /// </summary>
    public void PlaySequence()
    {
        if (sequence == null)
        {
            Debug.LogWarning("[DialogTriggerZone] No sequence assigned.", this);
            return;
        }

        if (_manager == null) return;
        if (skipIfDialogActive && _manager.IsPlaying) return;

        _manager.Play(sequence);
    }

    /// <summary>Swap the sequence at runtime.</summary>
    public void SetSequence(DialogSequence newSequence) => sequence = newSequence;
}
