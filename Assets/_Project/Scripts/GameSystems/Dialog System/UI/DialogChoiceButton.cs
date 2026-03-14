using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Optional — only needed if you manually place Button GameObjects and want
/// click-to-select as a fallback. Q/E keyboard input is handled by DialogManager directly.
///
/// If you're using the two fixed choice GameObjects with Q/E only, you don't
/// need this component at all.
/// </summary>
[RequireComponent(typeof(Button))]
public class DialogChoiceButton : MonoBehaviour
{
    [Tooltip("TMP label. Auto-found in children if not assigned.")]
    [SerializeField] private TextMeshProUGUI labelText;

    private DialogChoice _choice;
    private Button _button;

    private void Awake()
    {
        _button = GetComponent<Button>();

        if (labelText == null)
            labelText = GetComponentInChildren<TextMeshProUGUI>();

        _button.onClick.AddListener(OnClick);
    }

    private void OnDestroy()
    {
        // Always clean up listener to avoid memory leaks
        _button.onClick.RemoveListener(OnClick);
    }

    /// <summary>Called to configure this button for a given choice.</summary>
    public void Setup(DialogChoice choice)
    {
        _choice = choice;
        if (labelText != null) labelText.text = choice.label;
    }

    private void OnClick() => DialogManager.Instance?.SelectChoice(_choice);
}
