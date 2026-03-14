using UnityEngine;

/// <summary>
/// Bridges DialogManager sequence events to your FirstPersonController.
/// Disables movement/look when a locking sequence starts, restores on end.
///
/// Attach alongside FirstPersonController on the player root.
/// Adapt the commented lines to match your controller's actual API.
/// </summary>
[AddComponentMenu("Dialog/Dialog Player Lock")]
public class DialogPlayerLock : MonoBehaviour
{
    [Header("References (auto-found if blank)")]
    [SerializeField] private FirstPersonController firstPersonController;

    // Cached to avoid repeated Instance lookups
    private DialogManager _manager;
    private bool _subscribed;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (firstPersonController == null)
            firstPersonController = GetComponent<FirstPersonController>();
    }

    private void OnEnable()  => TrySubscribe();

    private void Start()
    {
        // Fallback: DialogManager.Instance may not exist yet during OnEnable
        // depending on script execution order. Start() is guaranteed post-Awake.
        if (!_subscribed) TrySubscribe();
    }

    private void OnDisable() => Unsubscribe();

    private void TrySubscribe()
    {
        if (_subscribed) return;

        _manager = DialogManager.Instance;
        if (_manager == null) return;

        _manager.OnSequenceStart += OnSequenceStart;
        _manager.OnSequenceEnd   += OnSequenceEnd;
        _subscribed = true;
    }

    private void Unsubscribe()
    {
        if (!_subscribed || _manager == null) return;
        _manager.OnSequenceStart -= OnSequenceStart;
        _manager.OnSequenceEnd   -= OnSequenceEnd;
        _subscribed = false;
    }

    // ── Handlers ──────────────────────────────────────────────────────────

    private void OnSequenceStart(DialogSequence sequence)
    {
        if (firstPersonController == null) return;

        // Uncomment and adapt to your FirstPersonController's API:
        // if (sequence.lockMovement) firstPersonController.canMove = false;
        // if (sequence.lockLook)     firstPersonController.canLook = false;
    }

    private void OnSequenceEnd(DialogSequence sequence)
    {
        if (firstPersonController == null) return;

        // if (sequence.lockMovement) firstPersonController.canMove = true;
        // if (sequence.lockLook)     firstPersonController.canLook = true;
    }
}
