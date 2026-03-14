using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using UnityEditor.SceneManagement;

namespace LazyCat.PhysicsBaker
{
    /// <summary>
    /// Physics Baker - Simulates physics in the editor and bakes final resting
    /// positions/rotations back into the scene so runtime has zero startup physics cost.
    /// Open via Tools / Lazy Cat / Physics Baker
    /// </summary>
    public class PhysicsBakerWindow : EditorWindow
    {
        // --- Settings ---
        private float simulationDuration = 5f;
        private float timeStep = 0.02f;
        private int constraintIterations = 10;
        private bool includeInactive = false;
        private bool zeroVelocityAfterBake = true;
        private bool setKinematicAfterBake = false;

        // --- Filter ---
        private LayerMask targetLayers = ~0;
        private string targetTag = "Untagged";

        // --- State ---
        private bool isBaking = false;
        private float progress = 0f;
        private string statusMessage = "Ready to bake.";

        // --- Foldouts ---
        private bool showSimulationSettings = true;
        private bool showFilterSettings = false;
        private bool showPostBakeSettings = true;

        // --- Undo / Restore ---
        private struct RbSnapshot
        {
            public Transform transform;
            public Vector3 position;
            public Quaternion rotation;
            public bool wasKinematic;
        }

        private List<RbSnapshot> snapshots = new List<RbSnapshot>();

        // -----------------------------------------------------------------------

        [MenuItem("Tools/Lazy Cat/Physics Baker")]
        public static void ShowWindow()
        {
            PhysicsBakerWindow window = GetWindow<PhysicsBakerWindow>("Physics Baker");
            window.minSize = new Vector2(380, 560);
            window.Show();
        }

        // -----------------------------------------------------------------------
        #region GUI

        void OnGUI()
        {
            DrawHeader();

            EditorGUILayout.Space(8);
            DrawSimulationSettings();

            EditorGUILayout.Space(5);
            DrawFilterSettings();

            EditorGUILayout.Space(5);
            DrawPostBakeSettings();

            EditorGUILayout.Space(10);
            DrawStatusBar();

            EditorGUILayout.Space(10);
            DrawBakeButtons();

            EditorGUILayout.Space(8);
            DrawRestoreButton();

            EditorGUILayout.Space(8);
            DrawTipsBox();
        }

        void DrawHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("🐱 Lazy Cat Physics Baker", EditorStyles.boldLabel);
            GUILayout.Label("Simulate physics in editor → bake resting positions into scene", EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();
        }

        void DrawSimulationSettings()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            showSimulationSettings = EditorGUILayout.Foldout(showSimulationSettings, "Simulation Settings", true, EditorStyles.foldoutHeader);

            if (showSimulationSettings)
            {
                EditorGUI.indentLevel++;

                simulationDuration = EditorGUILayout.Slider(
                    new GUIContent("Duration (s)", "How many seconds of physics to simulate"),
                    simulationDuration, 0.1f, 30f);

                timeStep = EditorGUILayout.Slider(
                    new GUIContent("Time Step (s)", "Physics step size — smaller = more accurate, slower bake"),
                    timeStep, 0.005f, 0.05f);

                constraintIterations = EditorGUILayout.IntSlider(
                    new GUIContent("Solver Iterations", "Physics constraint iterations per step — higher = more stable joints"),
                    constraintIterations, 1, 20);

                includeInactive = EditorGUILayout.Toggle(
                    new GUIContent("Include Inactive", "Also simulate Rigidbodies on inactive GameObjects"),
                    includeInactive);

                EditorGUILayout.Space(3);

                int totalSteps = Mathf.CeilToInt(simulationDuration / timeStep);
                EditorGUILayout.HelpBox(
                    $"Will run {totalSteps} physics steps ({simulationDuration}s ÷ {timeStep}s).\n" +
                    "Large step counts may freeze the editor briefly — keep under ~2000 steps.",
                    totalSteps > 2000 ? MessageType.Warning : MessageType.Info);

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawFilterSettings()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            showFilterSettings = EditorGUILayout.Foldout(showFilterSettings, "Filter (Optional)", true, EditorStyles.foldoutHeader);

            if (showFilterSettings)
            {
                EditorGUI.indentLevel++;

                targetLayers = EditorGUILayout.MaskField(
                    new GUIContent("Layer Mask", "Only bake Rigidbodies on these layers. Default = Everything."),
                    targetLayers, UnityEditorInternal.InternalEditorUtility.layers);

                targetTag = EditorGUILayout.TagField(
                    new GUIContent("Tag Filter", "Only bake Rigidbodies with this tag. Untagged = no filter."),
                    targetTag);

                EditorGUILayout.HelpBox(
                    "Leave Layer Mask = Everything and Tag = Untagged to bake all Rigidbodies in the scene.",
                    MessageType.Info);

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawPostBakeSettings()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            showPostBakeSettings = EditorGUILayout.Foldout(showPostBakeSettings, "Post-Bake", true, EditorStyles.foldoutHeader);

            if (showPostBakeSettings)
            {
                EditorGUI.indentLevel++;

                zeroVelocityAfterBake = EditorGUILayout.Toggle(
                    new GUIContent("Zero Velocity", "Reset velocity & angular velocity after bake (recommended)"),
                    zeroVelocityAfterBake);

                setKinematicAfterBake = EditorGUILayout.Toggle(
                    new GUIContent("Set Kinematic", "Mark all baked Rigidbodies as Is Kinematic — zero runtime physics cost"),
                    setKinematicAfterBake);

                EditorGUILayout.HelpBox(
                    "• Zero Velocity: Prevents objects from flying on Play\n" +
                    "• Set Kinematic: Freezes objects in baked positions (best for static props)",
                    MessageType.Info);

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawStatusBar()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("Status", EditorStyles.boldLabel);

            if (isBaking)
            {
                Rect r = EditorGUILayout.GetControlRect(false, 18);
                EditorGUI.ProgressBar(r, progress, $"Simulating... {Mathf.RoundToInt(progress * 100)}%");
            }
            else
            {
                EditorGUILayout.LabelField(statusMessage, EditorStyles.wordWrappedLabel);
            }

            EditorGUILayout.EndVertical();
        }

        void DrawBakeButtons()
        {
            GUI.enabled = !isBaking;

            EditorGUILayout.BeginHorizontal();

            GUI.backgroundColor = Color.green;
            if (GUILayout.Button("▶  Bake All Rigidbodies", GUILayout.Height(36)))
            {
                BakePhysics(GetAllRigidbodies());
            }

            GUI.backgroundColor = new Color(0.5f, 0.8f, 1f);
            if (GUILayout.Button("▶  Bake Selection", GUILayout.Height(36)))
            {
                BakePhysics(GetSelectedRigidbodies());
            }

            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            GUI.enabled = true;
        }

        void DrawRestoreButton()
        {
            GUI.enabled = !isBaking && snapshots.Count > 0;
            GUI.backgroundColor = new Color(1f, 0.7f, 0.3f);

            string restoreLabel = snapshots.Count > 0
                ? $"↩  Restore Original Positions ({snapshots.Count} objects)"
                : "↩  Restore (bake first)";

            if (GUILayout.Button(restoreLabel, GUILayout.Height(28)))
            {
                RestoreSnapshots();
            }

            GUI.backgroundColor = Color.white;
            GUI.enabled = true;
        }

        void DrawTipsBox()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("Tips", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "1. Drop objects above surfaces, hit Bake All — they'll fall and settle.\n" +
                "2. Use Bake Selection for just a few objects.\n" +
                "3. Set Kinematic after bake = zero runtime cost for settled props.\n" +
                "4. Ctrl+Z works! Or use Restore to undo the whole bake at once.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
        }

        #endregion

        // -----------------------------------------------------------------------
        #region Bake Logic

        void BakePhysics(List<Rigidbody> rigidbodies)
        {
            if (rigidbodies == null || rigidbodies.Count == 0)
            {
                statusMessage = "No Rigidbodies found to bake!";
                Repaint();
                return;
            }

            // Snapshot for restore
            TakeSnapshots(rigidbodies);

            // Take over physics simulation
            SimulationMode wasSimulationMode = Physics.simulationMode;
            int prevSolverIterations = Physics.defaultSolverIterations;

            Physics.simulationMode = SimulationMode.Script;
            Physics.defaultSolverIterations = constraintIterations;

            isBaking = true;
            progress = 0f;
            Repaint();

            int totalSteps = Mathf.CeilToInt(simulationDuration / timeStep);

            for (int i = 0; i < totalSteps; i++)
            {
                Physics.Simulate(timeStep);
                progress = (float)(i + 1) / totalSteps;

                if (i % 20 == 0)
                    Repaint();
            }

            // Restore Unity physics settings
            Physics.simulationMode = wasSimulationMode;
            Physics.defaultSolverIterations = prevSolverIterations;

            // Write positions back
            int bakedCount = ApplyBakedPositions(rigidbodies);

            isBaking = false;
            progress = 1f;
            statusMessage = $"✓ Done! Baked {bakedCount} Rigidbodies over {simulationDuration}s.";

            EditorSceneManager.MarkAllScenesDirty();
            Repaint();

            Debug.Log($"[LazyCat PhysicsBaker] Baked {bakedCount} Rigidbodies. Duration: {simulationDuration}s, Steps: {totalSteps}");
        }

        int ApplyBakedPositions(List<Rigidbody> rigidbodies)
        {
            int count = 0;

            foreach (Rigidbody rb in rigidbodies)
            {
                if (rb == null) continue;

                Undo.RecordObject(rb.transform, "Physics Bake");
                rb.transform.position = rb.position;
                rb.transform.rotation = rb.rotation;

                if (zeroVelocityAfterBake)
                {
                    rb.linearVelocity        = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }

                if (setKinematicAfterBake)
                {
                    Undo.RecordObject(rb, "Physics Bake - Kinematic");
                    rb.isKinematic = true;
                }

                count++;
            }

            return count;
        }

        void TakeSnapshots(List<Rigidbody> rigidbodies)
        {
            snapshots.Clear();

            foreach (Rigidbody rb in rigidbodies)
            {
                if (rb == null) continue;

                snapshots.Add(new RbSnapshot
                {
                    transform    = rb.transform,
                    position     = rb.transform.position,
                    rotation     = rb.transform.rotation,
                    wasKinematic = rb.isKinematic
                });
            }
        }

        void RestoreSnapshots()
        {
            if (snapshots.Count == 0) return;

            foreach (RbSnapshot snap in snapshots)
            {
                if (snap.transform == null) continue;

                Undo.RecordObject(snap.transform, "Physics Bake Restore");
                snap.transform.position = snap.position;
                snap.transform.rotation = snap.rotation;

                Rigidbody rb = snap.transform.GetComponent<Rigidbody>();
                if (rb != null && setKinematicAfterBake)
                {
                    Undo.RecordObject(rb, "Physics Bake Restore - Kinematic");
                    rb.isKinematic = snap.wasKinematic;
                }
            }

            int restored = snapshots.Count;
            snapshots.Clear();

            EditorSceneManager.MarkAllScenesDirty();
            statusMessage = $"↩ Restored {restored} objects to original positions.";
            Repaint();

            Debug.Log($"[LazyCat PhysicsBaker] Restored {restored} objects.");
        }

        #endregion

        // -----------------------------------------------------------------------
        #region Rigidbody Collection

        List<Rigidbody> GetAllRigidbodies()
        {
            var result = new List<Rigidbody>();
            bool useTagFilter = !string.IsNullOrEmpty(targetTag) && targetTag != "Untagged";

            foreach (Rigidbody rb in Resources.FindObjectsOfTypeAll<Rigidbody>())
            {
                // Skip prefab assets — only scene objects
                if (string.IsNullOrEmpty(rb.gameObject.scene.name)) continue;

                if (!includeInactive && !rb.gameObject.activeInHierarchy) continue;

                // Layer filter (skip if layer not in mask)
                if (targetLayers != ~0 && (targetLayers & (1 << rb.gameObject.layer)) == 0) continue;

                // Tag filter
                if (useTagFilter && !rb.CompareTag(targetTag)) continue;

                result.Add(rb);
            }

            return result;
        }

        List<Rigidbody> GetSelectedRigidbodies()
        {
            var result = new List<Rigidbody>();

            if (Selection.gameObjects.Length == 0)
            {
                statusMessage = "Nothing selected! Select objects in the hierarchy first.";
                Repaint();
                return result;
            }

            foreach (GameObject go in Selection.gameObjects)
            {
                Rigidbody[] rbs = go.GetComponentsInChildren<Rigidbody>(includeInactive);
                foreach (Rigidbody rb in rbs)
                {
                    if (!result.Contains(rb))
                        result.Add(rb);
                }
            }

            if (result.Count == 0)
            {
                statusMessage = "No Rigidbodies found in selection (checked children too).";
                Repaint();
            }

            return result;
        }

        #endregion
    }
}
