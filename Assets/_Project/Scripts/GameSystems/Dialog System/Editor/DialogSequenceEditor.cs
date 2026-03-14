#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;

/// <summary>
/// Custom Inspector for DialogSequence — preview table + Play-in-Editor button.
/// </summary>
[CustomEditor(typeof(DialogSequence))]
public class DialogSequenceEditor : Editor
{
    private bool _showPreview = true;

    public override void OnInspectorGUI()
    {
        var seq = (DialogSequence)target;

        DrawDefaultInspector();

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("─────────────────────────────", EditorStyles.centeredGreyMiniLabel);

        int lineCount = seq.lines?.Count ?? 0;
        _showPreview = EditorGUILayout.Foldout(_showPreview, $"Preview ({lineCount} lines)", true, EditorStyles.foldoutHeader);

        if (_showPreview && lineCount > 0)
        {
            EditorGUILayout.Space(4);

            for (int i = 0; i < lineCount; i++)
            {
                var line = seq.lines[i];
                if (line == null) continue;

                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"#{i}", GUILayout.Width(28));

                    string speakerName = line.speaker != null ? line.speaker.displayName : "<narrator>";
                    EditorGUILayout.LabelField(speakerName, EditorStyles.boldLabel, GUILayout.Width(100));

                    string preview = string.IsNullOrEmpty(line.text)
                        ? "<empty>"
                        : line.text.Length > 60 ? line.text.Substring(0, 57) + "…" : line.text;
                    EditorGUILayout.LabelField(preview, EditorStyles.wordWrappedMiniLabel);

                    string badge = line.HasChoices
                        ? $"[Q:{Trunc(line.choiceLeft.label)} E:{Trunc(line.choiceRight.label)}]"
                        : line.advanceMode == DialogLine.AdvanceMode.AutoAdvance
                            ? $"[auto {line.autoDelay:0.0}s]"
                            : "[input]";
                    EditorGUILayout.LabelField(badge, EditorStyles.centeredGreyMiniLabel, GUILayout.Width(110));
                }
            }
        }

        EditorGUILayout.Space(6);

        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button("▶  Play Sequence in Editor (Play Mode Only)"))
            {
                if (DialogManager.Instance != null)
                    DialogManager.Instance.Play(seq);
                else
                    Debug.LogWarning("[DialogSequenceEditor] No DialogManager in scene.");
            }
        }
    }

    private static string Trunc(string s, int max = 10) =>
        string.IsNullOrEmpty(s) ? "…" : s.Length <= max ? s : s.Substring(0, max - 1) + "…";
}
#endif
