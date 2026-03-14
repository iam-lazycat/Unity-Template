#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;

namespace LazyCat
{
    [CustomEditor(typeof(TriggerZone))]
    public class TriggerZoneEditor : Editor
    {
        // ─────────────────────────────────────────────────────────────────
        //  SessionState-backed properties
        //  SessionState survives inspector focus changes within a session.
        //  Each zone gets its own key via its instance ID.
        // ─────────────────────────────────────────────────────────────────

        private string SK(string field) => $"TZE_{target.GetInstanceID()}_{field}";

        // Fold state
        private bool FoldEvents  { get => SS("foldEv",  true);  set => SessionState.SetBool(SK("foldEv"),  value); }
        private bool FoldGizmos  { get => SS("foldGz",  true);  set => SessionState.SetBool(SK("foldGz"),  value); }
        private bool FoldDebug   { get => SS("foldDbg", true);  set => SessionState.SetBool(SK("foldDbg"), value); }

        // Debug toggles
        private bool DebugEnabled  { get => SS("dbgOn",   false); set => SessionState.SetBool(SK("dbgOn"),   value); }
        private bool LogFirstEnter { get => SS("dbgFE",   true);  set => SessionState.SetBool(SK("dbgFE"),   value); }
        private bool LogEnter      { get => SS("dbgE",    true);  set => SessionState.SetBool(SK("dbgE"),    value); }
        private bool LogExit       { get => SS("dbgX",    true);  set => SessionState.SetBool(SK("dbgX"),    value); }
        private bool LogStay       { get => SS("dbgS",    false); set => SessionState.SetBool(SK("dbgS"),    value); }
        private bool LogLimit      { get => SS("dbgL",    true);  set => SessionState.SetBool(SK("dbgL"),    value); }
        private bool ShowLog       { get => SS("dbgShow", true);  set => SessionState.SetBool(SK("dbgShow"), value); }
        private bool PauseOnEnter  { get => SS("dbgPE",   false); set => SessionState.SetBool(SK("dbgPE"),   value); }
        private bool PauseOnExit   { get => SS("dbgPX",   false); set => SessionState.SetBool(SK("dbgPX"),   value); }

        private bool SS(string field, bool def) => SessionState.GetBool(SK(field), def);

        // ─────────────────────────────────────────────────────────────────
        //  Static event log — outlives editor instance (focus changes)
        // ─────────────────────────────────────────────────────────────────

        private static readonly Dictionary<int, List<string>> s_logs
            = new Dictionary<int, List<string>>();

        private const int MaxLogLines = 80;
        private Vector2  _logScroll;

        private List<string> MyLog
        {
            get
            {
                int id = target.GetInstanceID();
                if (!s_logs.TryGetValue(id, out var list))
                    s_logs[id] = list = new List<string>();
                return list;
            }
        }

        // ─────────────────────────────────────────────────────────────────
        //  Static subscription registry — one active listener per zone
        // ─────────────────────────────────────────────────────────────────

        private static readonly Dictionary<int, TriggerZoneEditor> s_subs
            = new Dictionary<int, TriggerZoneEditor>();

        // ─────────────────────────────────────────────────────────────────
        //  Lifecycle
        // ─────────────────────────────────────────────────────────────────

        private void OnEnable()
        {
            // Re-hook listeners if debug was already on when user clicked away
            if (Application.isPlaying && DebugEnabled)
                Subscribe();

            // Use play-mode state changes to handle unsubscription — NOT OnDisable,
            // because OnDisable fires every time the user clicks a different object.
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private void OnDisable()
        {
            // Intentionally NOT unsubscribing here.
            // Only remove the play-mode callback to avoid leaks.
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        }

        private void OnPlayModeChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                // About to start playing: subscribe if debug is on
                case PlayModeStateChange.EnteredPlayMode:
                    if (DebugEnabled) Subscribe();
                    break;

                // Exiting play mode: clean up all listeners to avoid stale refs
                case PlayModeStateChange.ExitingPlayMode:
                    Unsubscribe();
                    break;
            }
        }

        // ─────────────────────────────────────────────────────────────────
        //  Subscribe / Unsubscribe
        // ─────────────────────────────────────────────────────────────────

        private void Subscribe()
        {
            var zone = (TriggerZone)target;
            int id   = zone.GetInstanceID();

            // If a previous editor instance was subscribed, remove its listeners first
            if (s_subs.TryGetValue(id, out var prev) && prev != null && prev != this)
                prev.RemoveListeners(zone);

            AddListeners(zone);
            s_subs[id] = this;
        }

        private void Unsubscribe()
        {
            var zone = target as TriggerZone;
            if (zone == null) return;

            int id = zone.GetInstanceID();
            if (s_subs.TryGetValue(id, out var owner) && owner == this)
            {
                RemoveListeners(zone);
                s_subs.Remove(id);
            }
        }

        private void AddListeners(TriggerZone zone)
        {
            zone.OnFirstEnter  .AddListener(OnDebugFirstEnter);
            zone.OnEnter       .AddListener(OnDebugEnter);
            zone.OnExit        .AddListener(OnDebugExit);
            zone.OnStay        .AddListener(OnDebugStay);
            zone.OnLimitReached.AddListener(OnDebugLimit);
        }

        private void RemoveListeners(TriggerZone zone)
        {
            zone.OnFirstEnter  .RemoveListener(OnDebugFirstEnter);
            zone.OnEnter       .RemoveListener(OnDebugEnter);
            zone.OnExit        .RemoveListener(OnDebugExit);
            zone.OnStay        .RemoveListener(OnDebugStay);
            zone.OnLimitReached.RemoveListener(OnDebugLimit);
        }

        // ─────────────────────────────────────────────────────────────────
        //  Debug callbacks
        // ─────────────────────────────────────────────────────────────────

        private void OnDebugFirstEnter()
        {
            if (LogFirstEnter)
                Log("[<color=#FFD700>FirstEnter</color>] First time triggered.");
        }

        private void OnDebugEnter()
        {
            if (!LogEnter) return;
            var z = (TriggerZone)target;
            Log($"[<color=#00FF88>Enter</color>] Object entered.  Count={z.EnterCount}  Inside={z.InsideCount}");
            if (PauseOnEnter && !EditorApplication.isPaused)
                EditorApplication.isPaused = true;
        }

        private void OnDebugExit()
        {
            if (!LogExit) return;
            var z = (TriggerZone)target;
            Log($"[<color=#FF6666>Exit</color>]  Object exited.   Inside={z.InsideCount}");
            if (PauseOnExit && !EditorApplication.isPaused)
                EditorApplication.isPaused = true;
        }

        private void OnDebugStay()
        {
            if (!LogStay) return;
            var z = (TriggerZone)target;
            Log($"[<color=#88CCFF>Stay</color>]  Stay threshold hit.  Inside={z.InsideCount}");
        }

        private void OnDebugLimit()
        {
            if (LogLimit)
                Log("[<color=#FF8800>Limit</color>] Enter limit reached — zone locked.");
        }

        private void Log(string richMsg)
        {
            string plain = System.Text.RegularExpressions.Regex.Replace(richMsg, "<.*?>", "");
            string line  = $"<b>{System.DateTime.Now:HH:mm:ss.ff}</b>  {richMsg}";

            var log = MyLog;
            log.Add(line);
            if (log.Count > MaxLogLines) log.RemoveAt(0);

            Debug.Log($"[TriggerZone '{((TriggerZone)target).name}']  {plain}", target);
            Repaint();
        }

        // ─────────────────────────────────────────────────────────────────
        //  Inspector GUI
        // ─────────────────────────────────────────────────────────────────

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var zone = (TriggerZone)target;

            // ── Shape ─────────────────────────────────────────────────────
            Section("Shape");

            var shapeProp = serializedObject.FindProperty("shape");
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(shapeProp, new GUIContent("Shape"));
            var shapeVal = (TriggerShape)shapeProp.enumValueIndex;

            EditorGUILayout.Space(2);

            switch (shapeVal)
            {
                case TriggerShape.Box:
                    Field("boxCenter", "Center");
                    Field("boxSize",   "Size");
                    break;
                case TriggerShape.Sphere:
                    Field("sphereCenter", "Center");
                    Field("sphereRadius", "Radius");
                    break;
                case TriggerShape.Capsule:
                    Field("capsuleCenter",    "Center");
                    Field("capsuleRadius",    "Radius");
                    Field("capsuleHeight",    "Height");
                    Field("capsuleDirection", "Direction");
                    break;
                case TriggerShape.Cylinder:
                    Field("cylinderCenter",    "Center");
                    Field("cylinderRadius",    "Radius");
                    Field("cylinderHeight",    "Height");
                    Field("cylinderDirection", "Direction");
                    break;
                case TriggerShape.Mesh:
                    Field("meshTrigger", "Mesh");
                    Field("meshCenter",  "Center");
                    Field("meshConvex",  "Convex");
                    EditorGUILayout.HelpBox("Mesh triggers require a convex mesh.", MessageType.Info);
                    break;
            }

            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                zone.ApplyShape();
                return;
            }

            EditorGUILayout.Space(6);

            // ── Filter ────────────────────────────────────────────────────
            Section("Filter");

            var tagProp = serializedObject.FindProperty("targetTag");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel(new GUIContent("Target Tag", "Blank = react to everything"));
            tagProp.stringValue = EditorGUILayout.TagField(tagProp.stringValue);
            EditorGUILayout.EndHorizontal();

            Field("useLayerMask", "Use Layer Mask");
            if (serializedObject.FindProperty("useLayerMask").boolValue)
                Field("triggerLayers", "Layers");

            EditorGUILayout.Space(6);

            // ── Behaviour ─────────────────────────────────────────────────
            Section("Behaviour");

            Field("enabled_", "Zone Enabled");

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Stay", EditorStyles.miniLabel);
            EditorGUI.indentLevel++;
            Field("stayThreshold", "Threshold (s)");
            Field("stayRepeat",    "Repeat");
            EditorGUI.indentLevel--;

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Cooldown & Limits", EditorStyles.miniLabel);
            EditorGUI.indentLevel++;
            Field("reEnterCooldown", "Re-Enter Cooldown (s)");
            Field("maxEnterCount",   "Max Enter Count  (0 = ∞)");
            EditorGUI.indentLevel--;

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("One-Shot Disable", EditorStyles.miniLabel);
            EditorGUI.indentLevel++;
            Field("disableAfterFirstEnter", "After First Enter");
            Field("disableAfterFirstStay",  "After First Stay");
            Field("disableAfterFirstExit",  "After First Exit");
            EditorGUI.indentLevel--;

            EditorGUILayout.Space(6);

            // ── Events ────────────────────────────────────────────────────
            FoldEvents = EditorGUILayout.Foldout(FoldEvents, "Events", true, EditorStyles.foldoutHeader);
            if (FoldEvents)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(serializedObject.FindProperty("OnFirstEnter"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("OnEnter"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("OnStay"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("OnExit"));

                if (serializedObject.FindProperty("maxEnterCount").intValue > 0)
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("OnLimitReached"));

                EditorGUILayout.PropertyField(serializedObject.FindProperty("OnZoneEnabled"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("OnZoneDisabled"));
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6);

            // ── Gizmos ────────────────────────────────────────────────────
            FoldGizmos = EditorGUILayout.Foldout(FoldGizmos, "Gizmos", true, EditorStyles.foldoutHeader);
            if (FoldGizmos)
            {
                EditorGUI.indentLevel++;
                Field("gizmoShowMode", "Show Mode");
                Field("gizmoColor",    "Color");

                EditorGUILayout.Space(2);
                Field("gizmoDrawFill", "Draw Fill");
                if (serializedObject.FindProperty("gizmoDrawFill").boolValue)
                    Field("gizmoFillAlpha", "Fill Alpha");

                EditorGUILayout.Space(2);
                Field("gizmoDrawWire", "Draw Wire");
                if (serializedObject.FindProperty("gizmoDrawWire").boolValue)
                    Field("gizmoWireAlpha", "Wire Alpha");

                EditorGUILayout.Space(2);
                Field("gizmoSelectedBrightness", "Selected Brightness");
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6);

            // ── Runtime ───────────────────────────────────────────────────
            if (Application.isPlaying)
            {
                Section("Runtime");
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.IntField("Enter Count",    zone.EnterCount);
                    EditorGUILayout.IntField("Inside Count",   zone.InsideCount);
                    EditorGUILayout.Toggle("Has Entered Once", zone.HasEnteredOnce);
                    EditorGUILayout.Toggle("Is Limited",       zone.IsLimited);
                    EditorGUILayout.Toggle("On Cooldown",      zone.IsOnCooldown);
                    if (zone.IsOnCooldown)
                        EditorGUILayout.FloatField("Cooldown Left (s)", zone.CooldownRemaining);
                }

                EditorGUILayout.Space(3);
                EditorGUILayout.LabelField("Actions", EditorStyles.miniLabel);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Enable"))  zone.EnableZone();
                if (GUILayout.Button("Disable")) zone.DisableZone();
                if (GUILayout.Button("Toggle"))  zone.ToggleZone();
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Reset All"))         zone.ResetZone();
                if (GUILayout.Button("Reset Count"))       zone.ResetEnterCount();
                if (GUILayout.Button("Reset First Enter")) zone.ResetFirstEnter();
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Clear Cooldown")) zone.ClearCooldown();
                if (GUILayout.Button("Unlock Limit"))   zone.UnlockLimit();
                EditorGUILayout.EndHorizontal();

                Repaint();
            }

            EditorGUILayout.Space(6);

            // ── Debug ─────────────────────────────────────────────────────
            FoldDebug = EditorGUILayout.Foldout(FoldDebug, "Debug", true, EditorStyles.foldoutHeader);
            if (FoldDebug)
            {
                EditorGUI.indentLevel++;

                // Master toggle
                EditorGUI.BeginChangeCheck();
                bool de = EditorGUILayout.Toggle(
                    new GUIContent("Enable Debug Logging",
                        "Hooks into zone events. Stays active even when you inspect other objects."),
                    DebugEnabled);
                if (EditorGUI.EndChangeCheck())
                {
                    DebugEnabled = de;
                    if (de && Application.isPlaying) Subscribe();
                    else                              Unsubscribe();
                }

                // Status hint
                if (!DebugEnabled)
                {
                    EditorGUILayout.HelpBox("Enable logging above to capture events.", MessageType.None);
                }
                else if (!Application.isPlaying)
                {
                    EditorGUILayout.HelpBox(
                        "Logging ON — listeners will attach when you enter Play Mode.",
                        MessageType.Info);
                }
                else
                {
                    bool active = s_subs.TryGetValue(zone.GetInstanceID(), out var sub) && sub == this;
                    EditorGUILayout.HelpBox(
                        active ? "● Listening for events." : "⚠ Not subscribed — click the zone to re-attach.",
                        active ? MessageType.None : MessageType.Warning);
                }

                if (DebugEnabled)
                {
                    EditorGUILayout.Space(2);
                    EditorGUILayout.LabelField("Log These Events", EditorStyles.miniLabel);
                    EditorGUI.indentLevel++;
                    LogFirstEnter = EditorGUILayout.Toggle("First Enter",   LogFirstEnter);
                    LogEnter      = EditorGUILayout.Toggle("Enter",         LogEnter);
                    LogExit       = EditorGUILayout.Toggle("Exit",          LogExit);
                    LogStay       = EditorGUILayout.Toggle("Stay",          LogStay);
                    LogLimit      = EditorGUILayout.Toggle("Limit Reached", LogLimit);
                    EditorGUI.indentLevel--;

                    EditorGUILayout.Space(2);
                    EditorGUILayout.LabelField("Breakpoints", EditorStyles.miniLabel);
                    EditorGUI.indentLevel++;
                    PauseOnEnter = EditorGUILayout.Toggle(
                        new GUIContent("Pause Editor on Enter",
                            "Freezes Play Mode the instant something enters."),
                        PauseOnEnter);
                    PauseOnExit = EditorGUILayout.Toggle(
                        new GUIContent("Pause Editor on Exit",
                            "Freezes Play Mode the instant something exits."),
                        PauseOnExit);
                    EditorGUI.indentLevel--;

                    EditorGUILayout.Space(4);

                    // ── Event Log ─────────────────────────────────────────
                    var log = MyLog;

                    EditorGUILayout.BeginHorizontal();
                    ShowLog = EditorGUILayout.Foldout(ShowLog,
                        $"Event Log  ({log.Count}/{MaxLogLines})", true);
                    if (GUILayout.Button("Clear", GUILayout.Width(50)))
                        log.Clear();
                    EditorGUILayout.EndHorizontal();

                    if (ShowLog)
                    {
                        if (log.Count > 0)
                        {
                            var style = new GUIStyle(EditorStyles.miniLabel)
                            {
                                richText = true,
                                wordWrap = false,
                            };

                            float lineH  = EditorGUIUtility.singleLineHeight + 2f;
                            float height = Mathf.Clamp(log.Count * lineH + 6f, 40f, 200f);

                            _logScroll = EditorGUILayout.BeginScrollView(
                                _logScroll, GUILayout.Height(height));

                            foreach (var line in log)
                                EditorGUILayout.LabelField(line, style);

                            if (Event.current.type == EventType.Repaint)
                                _logScroll.y = float.MaxValue;

                            EditorGUILayout.EndScrollView();
                        }
                        else
                        {
                            EditorGUILayout.LabelField(
                                "No events captured yet.",
                                EditorStyles.centeredGreyMiniLabel);
                        }
                    }
                }

                EditorGUI.indentLevel--;
            }

            serializedObject.ApplyModifiedProperties();
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private void Section(string label) =>
            EditorGUILayout.LabelField(label, EditorStyles.boldLabel);

        private void Field(string prop, string label) =>
            EditorGUILayout.PropertyField(
                serializedObject.FindProperty(prop),
                new GUIContent(label));
    }
}
#endif
