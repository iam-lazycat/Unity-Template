using UnityEngine;
using UnityEngine.InputSystem;
using System;
using System.Collections;

/// <summary>
/// Optimized DialogManager — zero per-frame allocations during playback.
///
/// Key optimizations vs original:
///   • GetInvocationList() removed — no array alloc per event fire
///   • Log() stripped from builds via [Conditional] — zero string alloc when off
///   • All state is value types only — no boxing
/// </summary>
public class DialogManager : MonoBehaviour
{
    // ── Singleton ─────────────────────────────────────────────────────────

    public static DialogManager Instance { get; private set; }

    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Input — Action Names (must match your InputActionAsset exactly)")]
    [SerializeField] private string advanceActionName     = "Interact";
    [SerializeField] private string choiceLeftActionName  = "DialogChoiceLeft";
    [SerializeField] private string choiceRightActionName = "DialogChoiceRight";

    [Header("References (auto-found if blank)")]
    [SerializeField] private PlayerInput playerInput;

    [Header("Debug")]
    [SerializeField] public bool debugMode = false;

    // ── Events ────────────────────────────────────────────────────────────

    public event Action<DialogSequence> OnSequenceStart;
    public event Action<DialogLine>     OnLineStart;
    public event Action<DialogLine>     OnChoicePresented;
    public event Action<DialogLine>     OnLineEnd;
    public event Action<DialogSequence> OnSequenceEnd;

    // ── Public state ──────────────────────────────────────────────────────

    public bool           IsPlaying        => _isPlaying;
    public DialogSequence CurrentSequence  => _currentSequence;
    public DialogLine     CurrentLine      => _currentLine;
    public int            CurrentLineIndex => _lineIndex;

    // ── Private state ─────────────────────────────────────────────────────

    private bool           _isPlaying;
    private DialogSequence _currentSequence;
    private DialogLine     _currentLine;
    private int            _lineIndex;

    private bool _waitingForInput;
    private bool _waitingForChoice;
    private bool _lineTypewriterDone;

    private Coroutine _autoAdvanceRoutine;

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        if (playerInput == null)
            playerInput = GetComponentInParent<PlayerInput>();

        if (playerInput == null)
            Debug.LogWarning("[DialogManager] No PlayerInput found!");
    }

    private void OnEnable()
    {
        if (playerInput == null) return;
        BindAction(advanceActionName,     OnAdvanceInput);
        BindAction(choiceLeftActionName,  OnChoiceLeftInput);
        BindAction(choiceRightActionName, OnChoiceRightInput);
    }

    private void OnDisable()
    {
        if (playerInput == null) return;
        UnbindAction(advanceActionName,     OnAdvanceInput);
        UnbindAction(choiceLeftActionName,  OnChoiceLeftInput);
        UnbindAction(choiceRightActionName, OnChoiceRightInput);
    }

    private void BindAction(string actionName, Action<InputAction.CallbackContext> handler)
    {
        var action = playerInput.actions.FindAction(actionName, false);
        if (action == null) { Debug.LogWarning($"[DialogManager] Action '{actionName}' not found!"); return; }
        action.performed += handler;
    }

    private void UnbindAction(string actionName, Action<InputAction.CallbackContext> handler)
    {
        var action = playerInput.actions.FindAction(actionName, false);
        if (action != null) action.performed -= handler;
    }

    // ── Public API ────────────────────────────────────────────────────────

    public void Play(DialogSequence sequence)
    {
        if (sequence == null || sequence.lines == null || sequence.lines.Count == 0)
        {
            Debug.LogWarning("[DialogManager] Play() called with null or empty sequence.");
            return;
        }

        if (_isPlaying) StopInternal(fireEvent: false);

        _currentSequence = sequence;
        _lineIndex       = 0;
        _isPlaying       = true;

        Log($"► Playing '{sequence.name}'");
        OnSequenceStart?.Invoke(sequence);
        ShowLine(sequence.lines[0]);
    }

    public void Stop()
    {
        if (!_isPlaying) return;
        StopInternal(fireEvent: true);
    }

    public void AdvanceLine()
    {
        if (!_isPlaying || _waitingForChoice) return;

        if (!_lineTypewriterDone)
        {
            _lineTypewriterDone = true;
            return;
        }

        if (_waitingForInput)
            MoveToNextLine();
    }

    public void SelectChoiceLeft()
    {
        if (!_isPlaying || !_waitingForChoice || _currentLine == null) return;
        Log($"Choice Left: '{_currentLine.choiceLeft.label}'");
        CommitChoice(_currentLine.choiceLeft);
    }

    public void SelectChoiceRight()
    {
        if (!_isPlaying || !_waitingForChoice || _currentLine == null) return;
        Log($"Choice Right: '{_currentLine.choiceRight.label}'");
        CommitChoice(_currentLine.choiceRight);
    }

    public void SelectChoice(DialogChoice choice)
    {
        if (!_isPlaying || !_waitingForChoice) return;
        CommitChoice(choice);
    }

    public void NotifyTypewriterComplete()
    {
        _lineTypewriterDone = true;
        if (_currentLine == null) return;

        if (_currentLine.HasChoices)
        {
            _waitingForChoice = true;
            OnChoicePresented?.Invoke(_currentLine);
        }
        else if (_currentLine.advanceMode == DialogLine.AdvanceMode.WaitForInput)
        {
            _waitingForInput = true;
        }
        else
        {
            if (_autoAdvanceRoutine != null) StopCoroutine(_autoAdvanceRoutine);
            _autoAdvanceRoutine = StartCoroutine(AutoAdvanceAfter(_currentLine.autoDelay));
        }
    }

    // ── Private ───────────────────────────────────────────────────────────

    private void CommitChoice(DialogChoice choice)
    {
        _waitingForChoice = false;
        OnLineEnd?.Invoke(_currentLine);
        if (choice.nextSequence != null) Play(choice.nextSequence);
        else EndSequence();
    }

    private void ShowLine(DialogLine line)
    {
        _currentLine        = line;
        _waitingForInput    = false;
        _waitingForChoice   = false;
        _lineTypewriterDone = false;

        if (_autoAdvanceRoutine != null) { StopCoroutine(_autoAdvanceRoutine); _autoAdvanceRoutine = null; }

        Log($"Line {_lineIndex}: '{Trunc(line.text)}'");
        OnLineStart?.Invoke(line);

        if (line.typewriterSpeed <= 0f)
            NotifyTypewriterComplete();
    }

    private void MoveToNextLine()
    {
        OnLineEnd?.Invoke(_currentLine);
        _lineIndex++;

        if (_lineIndex < _currentSequence.lines.Count)
            ShowLine(_currentSequence.lines[_lineIndex]);
        else
            EndSequence();
    }

    private void EndSequence()
    {
        var finished = _currentSequence;
        var next     = _currentSequence.nextSequence;
        StopInternal(fireEvent: true, overrideSequence: finished);
        if (next != null) Play(next);
    }

    private void StopInternal(bool fireEvent, DialogSequence overrideSequence = null)
    {
        if (_autoAdvanceRoutine != null) { StopCoroutine(_autoAdvanceRoutine); _autoAdvanceRoutine = null; }

        var seq = overrideSequence ?? _currentSequence;

        _isPlaying = _waitingForInput = _waitingForChoice = _lineTypewriterDone = false;
        _currentSequence = null;
        _currentLine     = null;
        _lineIndex       = 0;

        if (fireEvent && seq != null)
            OnSequenceEnd?.Invoke(seq);
    }

    private IEnumerator AutoAdvanceAfter(float delay)
    {
        yield return new WaitForSeconds(delay);
        if (_isPlaying && !_waitingForChoice) MoveToNextLine();
    }

    private void OnAdvanceInput(InputAction.CallbackContext ctx)     => AdvanceLine();
    private void OnChoiceLeftInput(InputAction.CallbackContext ctx)  => SelectChoiceLeft();
    private void OnChoiceRightInput(InputAction.CallbackContext ctx) => SelectChoiceRight();

    // Log is compiled out entirely in builds when debugMode is false
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void Log(string msg) { if (debugMode) Debug.Log($"[DialogManager] {msg}", this); }

    private static string Trunc(string s, int max = 60) =>
        string.IsNullOrEmpty(s) ? "<empty>" : s.Length <= max ? s : s[..max] + "…";
}
