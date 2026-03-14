using UnityEngine;
using UnityEngine.Events;
using System.Collections;
public struct ButtonState
{
    public bool isSpent;
    public bool toggleState;

    public static ButtonState Default => new ButtonState
    {
        isSpent = false,
        toggleState = false
    };
}
public class ButtonInteractable : MonoBehaviour, IInteractable
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Press Animation")]
    [Tooltip("Local axis the button face moves along when pressed.\n" +
             "Vector3.back = into the wall, Vector3.down = floor-mounted button.")]
    [SerializeField] private Vector3 pressAxis   = Vector3.back;

    [Tooltip("How far (metres) the button face travels inward.")]
    [SerializeField] private float pressDepth    = 0.012f;

    [Tooltip("How long the button stays fully depressed before springing back.")]
    [SerializeField] private float holdDuration  = 0.08f;

    [Tooltip("Speed of the press-in movement (units/sec).")]
    [SerializeField] private float pressSpeed    = 20f;

    [Tooltip("Speed of the spring-back movement. Lower = softer return.")]
    [SerializeField] private float releaseSpeed  = 10f;

    [Header("Timing")]
    [Tooltip("Seconds after a full press-and-release before the button is usable again.")]
    [SerializeField] private float cooldownDuration = 1.5f;

    [Header("Behaviour")]
    [Tooltip("If true, button can only ever be pressed once.")]
    [SerializeField] private bool oneShot = false;

    [Tooltip("If true, each press alternates between OnToggleOn and OnToggleOff.\n" +
             "If false, OnPressed fires every press and toggle events are ignored.")]
    [SerializeField] private bool toggleMode = false;

    [Tooltip("Starting toggle state (only relevant when toggleMode = true).\n" +
             "True = starts ON — first press will fire OnToggleOff.")]
    [SerializeField] private bool startsToggled = false;

    // ── Events ────────────────────────────────────────────────────────────

    [Header("Events")]
    [Tooltip("Fired on every press regardless of mode. Good for sounds, particles, etc.")]
    public UnityEvent OnPressed;

    [Tooltip("Toggle mode only — fired when state flips to ON.\n" +
             "e.g. door.SetLocked(false), light.SetActive(true)")]
    public UnityEvent OnToggleOn;

    [Tooltip("Toggle mode only — fired when state flips to OFF.\n" +
             "e.g. door.SetLocked(true), light.SetActive(false)")]
    public UnityEvent OnToggleOff;

    [Tooltip("Fired when the cooldown finishes and the button is ready again.")]
    public UnityEvent OnCooldownEnd;

    [Tooltip("Fired once when a one-shot button has been used up.")]
    public UnityEvent OnSpent;

    // ── State ─────────────────────────────────────────────────────────────

    private Vector3 _restLocalPosition;
    private Vector3 _pressedLocalPosition;

    private bool _isAnimating;
    private ButtonState _state = ButtonState.Default;
    private bool _onCooldown;  // local only — cooldown is visual feedback only

    // ── IInteractable ─────────────────────────────────────────────────────

    public string InteractionPrompt => "";

    public bool CanInteract(InteractionContext ctx)
        => !_isAnimating && !_onCooldown && !_state.isSpent;

    public void OnInteract(InteractionContext ctx)
    {
        if (!CanInteract(ctx)) return;
        StartCoroutine(PressSequence());
    }

    public void OnSecondaryInteract(InteractionContext ctx) { }
    public void OnFocusEnter(InteractionContext ctx)        { }
    public void OnFocusExit(InteractionContext ctx)         { }

    // ── Public API ────────────────────────────────────────────────────────

    /// <summary>Trigger a press from code — cutscenes, tutorials, etc.</summary>
    public void SimulatePress()
    {
        if (!_isAnimating && !_state.isSpent)
            StartCoroutine(PressSequence());
    }

    /// <summary>Re-enable a one-shot button.</summary>
    public void ResetSpent()
    {
        var next = _state;
        next.isSpent = false;
        RequestStateChange(next);
    }
    /// <summary>Set toggle state without pressing — use for save/load restore.</summary>
    public void SetToggleState(bool on)
    {
        var next = _state;
        next.toggleState = on;
        RequestStateChange(next);
    }


    /// <summary>Is the button currently in the ON toggle state?</summary>
    public bool ToggleState => _state.toggleState;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        _restLocalPosition    = transform.localPosition;
        _pressedLocalPosition = _restLocalPosition + pressAxis.normalized * pressDepth;
        var next = _state;
        next.toggleState = startsToggled;
        RequestStateChange(next);
    }

    // ── Press sequence ────────────────────────────────────────────────────

    private IEnumerator PressSequence()
    {
        _isAnimating = true;

        // 1. Press in
        yield return MoveButton(_pressedLocalPosition, pressSpeed);

        // 2. Fire events at the bottom of the stroke
        OnPressed?.Invoke();

        if (toggleMode)
        {
            var next = _state;
            next.toggleState = !_state.toggleState;
            RequestStateChange(next);

            if (_state.toggleState)
                OnToggleOn?.Invoke();
            else
                OnToggleOff?.Invoke();
        }

        // 3. Hold depressed
        yield return new WaitForSeconds(holdDuration);

        // 4. Spring back
        yield return MoveButton(_restLocalPosition, releaseSpeed);

        _isAnimating = false;

        // 5. Spent or cooldown
        if (oneShot)
        {
            var next = _state;
            next.isSpent = true;
            RequestStateChange(next);
            OnSpent?.Invoke();
        }
        else
        {
            StartCoroutine(Cooldown());
        }
    }

    private IEnumerator MoveButton(Vector3 target, float speed)
    {
        while (Vector3.Distance(transform.localPosition, target) > 0.0001f)
        {
            transform.localPosition = Vector3.MoveTowards(
                transform.localPosition,
                target,
                speed * Time.deltaTime);
            yield return null;
        }
        transform.localPosition = target;
    }

    private IEnumerator Cooldown()
    {
        _onCooldown = true;
        yield return new WaitForSeconds(cooldownDuration);
        _onCooldown = false;
        OnCooldownEnd?.Invoke();
    }

    private void RequestStateChange(ButtonState next) => ApplyState(next);

    private void ApplyState(ButtonState next)
    {
        _state = next;
    }

    // ── Editor ────────────────────────────────────────────────────────────

#if UNITY_EDITOR
    [ContextMenu("Simulate Press")]
    private void DebugPress()
    {
        if (Application.isPlaying) SimulatePress();
    }

    private void OnDrawGizmosSelected()
    {
        // Show press direction arrow
        Gizmos.color = Color.cyan;
        Vector3 dir = transform.TransformDirection(pressAxis.normalized);
        Gizmos.DrawLine(transform.position, transform.position + dir * pressDepth * 50f);
        Gizmos.DrawWireSphere(transform.position + dir * pressDepth * 50f, 0.02f);
    }
#endif
}
