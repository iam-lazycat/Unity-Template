#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;

[CustomEditor(typeof(SwitchInteractable))]
public class SwitchInteractableEditor : Editor
{
    private bool _foldGameObjects = true;
    private bool _foldBehaviours  = false;
    private bool _foldLights      = false;
    private bool _foldRenderers   = false;
    private bool _foldAnimators   = false;
    private bool _foldAudio       = false;
    private bool _foldEvents      = false;

    private SerializedProperty _startsOn, _oneShot, _transitionDelay;
    private SerializedProperty _onObjects, _offObjects;
    private SerializedProperty _onBehaviours, _offBehaviours;
    private SerializedProperty _lights, _renderers, _animators, _audioSources;
    private SerializedProperty _onTurnedOn, _onTurnedOff, _onStateChanged;

    private GUIStyle _headerStyle;
    private GUIStyle _statusOnStyle;
    private GUIStyle _statusOffStyle;
    private bool     _stylesBuilt;

    private void OnEnable()
    {
        _startsOn        = serializedObject.FindProperty("startsOn");
        _oneShot         = serializedObject.FindProperty("oneShot");
        _transitionDelay = serializedObject.FindProperty("transitionDelay");
        _onObjects       = serializedObject.FindProperty("onObjects");
        _offObjects      = serializedObject.FindProperty("offObjects");
        _onBehaviours    = serializedObject.FindProperty("onBehaviours");
        _offBehaviours   = serializedObject.FindProperty("offBehaviours");
        _lights          = serializedObject.FindProperty("lights");
        _renderers       = serializedObject.FindProperty("renderers");
        _animators       = serializedObject.FindProperty("animators");
        _audioSources    = serializedObject.FindProperty("audioSources");
        _onTurnedOn      = serializedObject.FindProperty("OnTurnedOn");
        _onTurnedOff     = serializedObject.FindProperty("OnTurnedOff");
        _onStateChanged  = serializedObject.FindProperty("OnStateChanged");
    }

    private void BuildStyles()
    {
        if (_stylesBuilt) return;
        _stylesBuilt = true;

        _headerStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 11 };

        _statusOnStyle = new GUIStyle(EditorStyles.helpBox)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            fontSize  = 11,
            normal    = { textColor = new Color(0.2f, 0.85f, 0.3f) },
        };

        _statusOffStyle = new GUIStyle(EditorStyles.helpBox)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
            fontSize  = 11,
            normal    = { textColor = new Color(0.6f, 0.6f, 0.6f) },
        };
    }

    public override void OnInspectorGUI()
    {
        BuildStyles();
        serializedObject.Update();

        var sw = (SwitchInteractable)target;

        if (Application.isPlaying)
        {
            string label = sw.IsOn
                ? (sw.IsTransitioning ? "⏳  PENDING ON"  : "●  ON")
                : (sw.IsTransitioning ? "⏳  PENDING OFF" : "○  OFF");
            GUILayout.Label(label, sw.IsOn ? _statusOnStyle : _statusOffStyle, GUILayout.Height(24));
            GUILayout.Space(4);
        }

        DrawSectionHeader("Settings");
        EditorGUILayout.PropertyField(_startsOn,        new GUIContent("Starts On"));
        EditorGUILayout.PropertyField(_oneShot,         new GUIContent("One Shot"));
        EditorGUILayout.PropertyField(_transitionDelay, new GUIContent("Transition Delay"));
        GUILayout.Space(6);

        DrawSectionHeader("Targets");

        _foldGameObjects = Foldout(_foldGameObjects, "GameObjects", _onObjects.arraySize + _offObjects.arraySize);
        if (_foldGameObjects)
        {
            EditorGUI.indentLevel++;
            DrawTwoColumnLists(_onObjects, "Active when ON", _offObjects, "Active when OFF");
            EditorGUI.indentLevel--;
        }

        _foldBehaviours = Foldout(_foldBehaviours, "Behaviours", _onBehaviours.arraySize + _offBehaviours.arraySize);
        if (_foldBehaviours)
        {
            EditorGUI.indentLevel++;
            DrawTwoColumnLists(_onBehaviours, "Enabled when ON", _offBehaviours, "Enabled when OFF");
            EditorGUI.indentLevel--;
        }

        _foldLights = Foldout(_foldLights, "Lights", _lights.arraySize);
        if (_foldLights)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(_lights, new GUIContent("Light Targets"), true);
            EditorGUI.indentLevel--;
        }

        _foldRenderers = Foldout(_foldRenderers, "Renderers", _renderers.arraySize);
        if (_foldRenderers)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(_renderers, new GUIContent("Renderer Targets"), true);
            EditorGUI.indentLevel--;
        }

        _foldAnimators = Foldout(_foldAnimators, "Animators", _animators.arraySize);
        if (_foldAnimators)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(_animators, new GUIContent("Animator Targets"), true);
            EditorGUI.indentLevel--;
        }

        _foldAudio = Foldout(_foldAudio, "Audio", _audioSources.arraySize);
        if (_foldAudio)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(_audioSources, new GUIContent("Audio Targets"), true);
            EditorGUI.indentLevel--;
        }

        GUILayout.Space(6);

        int eventCount = CountListeners(_onTurnedOn, _onTurnedOff, _onStateChanged);
        _foldEvents = Foldout(_foldEvents, "Events", eventCount);
        if (_foldEvents)
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.PropertyField(_onTurnedOn);
            EditorGUILayout.PropertyField(_onTurnedOff);
            EditorGUILayout.PropertyField(_onStateChanged);
            EditorGUI.indentLevel--;
        }

        GUILayout.Space(6);

        if (Application.isPlaying)
        {
            DrawSectionHeader("Controls");
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = !sw.IsOn;
            if (GUILayout.Button("Turn On",  GUILayout.Height(26))) sw.TurnOn();
            GUI.enabled = sw.IsOn;
            if (GUILayout.Button("Turn Off", GUILayout.Height(26))) sw.TurnOff();
            GUI.enabled = true;
            if (GUILayout.Button("Toggle",   GUILayout.Height(26), GUILayout.Width(64))) sw.Toggle();
            EditorGUILayout.EndHorizontal();
        }

        serializedObject.ApplyModifiedProperties();
        if (Application.isPlaying) Repaint();
    }

    private void DrawSectionHeader(string label)
    {
        GUILayout.Space(2);
        EditorGUILayout.LabelField(label, _headerStyle);
        var rect = GUILayoutUtility.GetLastRect();
        rect.y     += EditorGUIUtility.singleLineHeight - 1;
        rect.height = 1f;
        EditorGUI.DrawRect(rect, new Color(0.35f, 0.35f, 0.35f, 0.5f));
        GUILayout.Space(5);
    }

    private bool Foldout(bool state, string label, int count)
    {
        string full = count > 0 ? $"{label}  ({count})" : label;
        var rect = GUILayoutUtility.GetRect(GUIContent.none, EditorStyles.foldoutHeader);
        bool result = EditorGUI.Foldout(rect, state, full, true, EditorStyles.foldoutHeader);
        GUILayout.Space(2);
        return result;
    }

    private void DrawTwoColumnLists(SerializedProperty left, string leftLabel,
                                     SerializedProperty right, string rightLabel)
    {
        float half = (EditorGUIUtility.currentViewWidth - 32f) * 0.5f;

        EditorGUILayout.BeginHorizontal();

        EditorGUILayout.BeginVertical(GUILayout.Width(half));
        EditorGUILayout.LabelField(leftLabel, EditorStyles.miniLabel);
        DrawSimpleList(left);
        EditorGUILayout.EndVertical();

        EditorGUILayout.BeginVertical(GUILayout.Width(half));
        EditorGUILayout.LabelField(rightLabel, EditorStyles.miniLabel);
        DrawSimpleList(right);
        EditorGUILayout.EndVertical();

        EditorGUILayout.EndHorizontal();
        GUILayout.Space(4);
    }

    private void DrawSimpleList(SerializedProperty list)
    {
        for (int i = 0; i < list.arraySize; i++)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(list.GetArrayElementAtIndex(i), GUIContent.none);
            if (GUILayout.Button("−", GUILayout.Width(20), GUILayout.Height(18)))
            {
                list.DeleteArrayElementAtIndex(i);
                break;
            }
            EditorGUILayout.EndHorizontal();
        }
        if (GUILayout.Button("+ Add", EditorStyles.miniButton))
            list.InsertArrayElementAtIndex(list.arraySize);
    }

    private int CountListeners(params SerializedProperty[] events)
    {
        int total = 0;
        foreach (var e in events)
        {
            var calls = e.FindPropertyRelative("m_PersistentCalls.m_Calls");
            if (calls != null) total += calls.arraySize;
        }
        return total;
    }
}
#endif
