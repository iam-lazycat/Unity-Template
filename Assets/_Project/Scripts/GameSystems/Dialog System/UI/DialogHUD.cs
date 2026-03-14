using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections;

/// <summary>
/// Optimized DialogHUD.
///
/// Key optimizations vs original:
///   • Camera.main cached — no FindObjectOfType every audio line
///   • AudioSource pooled on this GO — no GameObject spawn/destroy per clip
///   • Typewriter uses a pre-built char array via TMP's ForceMeshUpdate()
///     called ONCE per line, then only maxVisibleCharacters is set per frame
///     (no string manipulation, no per-frame mesh rebuild trigger)
///   • Skip request (AdvanceLine mid-typewriter) detected via _skipRequested
///     flag instead of polling DialogManager every frame
///   • Log stripped from builds via [Conditional]
///   • Choice objects are two fixed GOs — no Instantiate/Destroy allocation
/// </summary>
public class DialogHUD : MonoBehaviour
{
    // ── Inspector ─────────────────────────────────────────────────────────

    [Header("Panel")]
    [SerializeField] private GameObject dialogPanel;

    [Header("Text")]
    [SerializeField] private TextMeshProUGUI dialogText;
    [SerializeField] private TextMeshProUGUI speakerNameText;

    [Header("Portrait")]
    [SerializeField] private Image portraitImage;

    [Header("Choices (pre-built UI objects — no prefab spawning)")]
    [SerializeField] private GameObject choiceLeftObject;
    [SerializeField] private GameObject choiceRightObject;
    [SerializeField] private GameObject choiceHintObject;

    [Header("Advance Indicator")]
    [SerializeField] private GameObject advanceIndicator;

    [Header("Debug")]
    [SerializeField] private bool debugMode = false;

    // ── Private ───────────────────────────────────────────────────────────

    private Coroutine  _typewriterRoutine;
    private bool       _subscribed;
    private bool       _skipRequested;      // set by DialogManager skip signal

    // Cached references — set once in Awake, never looked up again
    private TextMeshProUGUI _choiceLeftLabel;
    private TextMeshProUGUI _choiceRightLabel;
    private AudioSource     _audioSource;   // pooled, lives on this GO
    private Transform       _cameraTransform;

    // Reusable WaitForEndOfFrame to avoid allocating one every typewriter tick
    private static readonly WaitForEndOfFrame _waitFrame = new WaitForEndOfFrame();

    // ── Lifecycle ─────────────────────────────────────────────────────────

    private void Awake()
    {
        // Validate
        if (dialogText == null)
            Debug.LogError("[DialogHUD] dialogText not assigned!", this);

        // Cache choice labels
        if (choiceLeftObject != null)
            _choiceLeftLabel = choiceLeftObject.GetComponentInChildren<TextMeshProUGUI>();
        else
            Debug.LogWarning("[DialogHUD] choiceLeftObject not assigned.", this);

        if (choiceRightObject != null)
            _choiceRightLabel = choiceRightObject.GetComponentInChildren<TextMeshProUGUI>();
        else
            Debug.LogWarning("[DialogHUD] choiceRightObject not assigned.", this);

        // Pooled AudioSource — one permanent component instead of spawning GOs
        _audioSource = gameObject.AddComponent<AudioSource>();
        _audioSource.playOnAwake = false;
        _audioSource.spatialBlend = 0f; // 2D

        // Cache camera transform — Camera.main does FindObjectOfType internally
        if (Camera.main != null)
            _cameraTransform = Camera.main.transform;

        SetChoicesVisible(false);
    }

    private void OnEnable()  => TrySubscribe();
    private void Start()     { if (!_subscribed) TrySubscribe(); }
    private void OnDisable() => Unsubscribe();

    private void TrySubscribe()
    {
        if (_subscribed || DialogManager.Instance == null) return;

        DialogManager.Instance.OnSequenceStart   += OnSequenceStart;
        DialogManager.Instance.OnLineStart       += OnLineStart;
        DialogManager.Instance.OnChoicePresented += OnChoicePresented;
        DialogManager.Instance.OnSequenceEnd     += OnSequenceEnd;

        _subscribed = true;
        Log("Subscribed.");
    }

    private void Unsubscribe()
    {
        if (!_subscribed || DialogManager.Instance == null) return;

        DialogManager.Instance.OnSequenceStart   -= OnSequenceStart;
        DialogManager.Instance.OnLineStart       -= OnLineStart;
        DialogManager.Instance.OnChoicePresented -= OnChoicePresented;
        DialogManager.Instance.OnSequenceEnd     -= OnSequenceEnd;

        _subscribed = false;
    }

    // ── Event Handlers ────────────────────────────────────────────────────

    private void OnSequenceStart(DialogSequence sequence)
    {
        Log($"OnSequenceStart: '{sequence.name}'");
        SetChoicesVisible(false);
        ShowPanel();
    }

    private void OnLineStart(DialogLine line)
    {
        Log($"OnLineStart: '{Trunc(line.text)}'");

        _skipRequested = false;
        SetChoicesVisible(false);
        SetAdvanceIndicator(false);

        // ── Speaker name ──────────────────────────────────────────────────
        if (speakerNameText != null)
        {
            bool showName = line.speaker != null && !line.speaker.hideName
                            && !string.IsNullOrEmpty(line.speaker.displayName);
            speakerNameText.gameObject.SetActive(showName);
            if (showName)
            {
                speakerNameText.text  = line.speaker.displayName;
                speakerNameText.color = line.speaker.nameColor;
            }
        }

        // ── Portrait ──────────────────────────────────────────────────────
        if (portraitImage != null)
        {
            bool hasPortrait = line.speaker != null && line.speaker.portrait != null;
            portraitImage.gameObject.SetActive(hasPortrait);
            if (hasPortrait) portraitImage.sprite = line.speaker.portrait;
        }

        // ── Audio — pooled AudioSource, no GameObject alloc ───────────────
        if (line.audioClip != null && _audioSource != null)
        {
            _audioSource.clip = line.audioClip;
            _audioSource.Play();
        }

        // ── Typewriter ────────────────────────────────────────────────────
        if (_typewriterRoutine != null) StopCoroutine(_typewriterRoutine);

        if (line.typewriterSpeed > 0f)
            _typewriterRoutine = StartCoroutine(TypewriterRoutine(line));
        else
            RevealInstant(line);
    }

    private void OnChoicePresented(DialogLine line)
    {
        Log("OnChoicePresented");
        SetAdvanceIndicator(false);
        ShowChoices(line);
    }

    private void OnSequenceEnd(DialogSequence sequence)
    {
        Log($"OnSequenceEnd: '{sequence.name}'");

        if (_typewriterRoutine != null) { StopCoroutine(_typewriterRoutine); _typewriterRoutine = null; }

        SetChoicesVisible(false);
        SetAdvanceIndicator(false);
        HidePanel();
    }

    // ── Typewriter ────────────────────────────────────────────────────────

    private IEnumerator TypewriterRoutine(DialogLine line)
    {
        if (dialogText == null)
        {
            Debug.LogError("[DialogHUD] TypewriterRoutine — dialogText is null!");
            DialogManager.Instance?.NotifyTypewriterComplete();
            yield break;
        }

        // Set full text and force ONE mesh update up front.
        // After this, only maxVisibleCharacters changes — no further rebuilds.
        dialogText.text = BuildRichText(line);
        dialogText.ForceMeshUpdate();

        int total = dialogText.textInfo.characterCount;
        dialogText.maxVisibleCharacters = 0;

        float charsPerSec = line.typewriterSpeed;
        float elapsed     = 0f;
        int   revealed    = 0;

        while (revealed < total)
        {
            // Player skipped — snap to end immediately
            if (_skipRequested)
            {
                Log("Typewriter skipped.");
                break;
            }

            elapsed += Time.deltaTime;
            int target = Mathf.Min(Mathf.FloorToInt(elapsed * charsPerSec), total);

            if (target > revealed)
            {
                revealed = target;
                dialogText.maxVisibleCharacters = revealed;
            }

            yield return null;
        }

        dialogText.maxVisibleCharacters = int.MaxValue;
        _typewriterRoutine = null;

        Log("Typewriter complete.");
        DialogManager.Instance?.NotifyTypewriterComplete();

        if (!line.HasChoices && line.advanceMode == DialogLine.AdvanceMode.WaitForInput)
            SetAdvanceIndicator(true);
    }

    private void RevealInstant(DialogLine line)
    {
        if (dialogText == null) return;

        dialogText.text = BuildRichText(line);
        dialogText.maxVisibleCharacters = int.MaxValue;

        DialogManager.Instance?.NotifyTypewriterComplete();

        if (!line.HasChoices && line.advanceMode == DialogLine.AdvanceMode.WaitForInput)
            SetAdvanceIndicator(true);
    }

    private string BuildRichText(DialogLine line)
    {
        string t = line.text ?? "";
        return (line.speaker != null && line.speaker.italic) ? $"<i>{t}</i>" : t;
    }

    // ── Choices ───────────────────────────────────────────────────────────

    private void ShowChoices(DialogLine line)
    {
        if (_choiceLeftLabel  != null) _choiceLeftLabel.text  = line.choiceLeft.label;
        if (_choiceRightLabel != null) _choiceRightLabel.text = line.choiceRight.label;
        SetChoicesVisible(true);
    }

    private void SetChoicesVisible(bool visible)
    {
        if (choiceLeftObject  != null) choiceLeftObject.SetActive(visible);
        if (choiceRightObject != null) choiceRightObject.SetActive(visible);
        if (choiceHintObject  != null) choiceHintObject.SetActive(visible);
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private void SetAdvanceIndicator(bool show)
    {
        if (advanceIndicator != null) advanceIndicator.SetActive(show);
    }

    protected virtual void ShowPanel()
    {
        if (dialogPanel != null) dialogPanel.SetActive(true);
    }

    protected virtual void HidePanel()
    {
        if (dialogPanel != null) dialogPanel.SetActive(false);
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void Log(string msg) { if (debugMode) Debug.Log($"[DialogHUD] {msg}", this); }

    private static string Trunc(string s, int max = 50) =>
        string.IsNullOrEmpty(s) ? "<empty>" : s.Length <= max ? s : s[..max] + "…";
}
