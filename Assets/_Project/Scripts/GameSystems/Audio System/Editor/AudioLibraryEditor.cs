#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using LazyCat.AudioSystem;

[CustomEditor(typeof(AudioLibrary))]
public class AudioLibraryEditor : Editor
{
    private Dictionary<string, bool> _foldouts = new();
    private HashSet<string> _duplicateFullKeys = new();

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        var categories = serializedObject.FindProperty("categories");

        RebuildDuplicateSet(categories);

        for (int i = 0; i < categories.arraySize; i++)
        {
            if (DrawCategory(categories, i))
                break;
        }

        GUILayout.Space(4);

        if (GUILayout.Button("Add Category"))
            AddEmptyCategory(categories);

        serializedObject.ApplyModifiedProperties();
    }

    // ─── Category ────────────────────────────────────────────────────────────

    // Returns true if a category was deleted (so caller can break the loop).
    private bool DrawCategory(SerializedProperty categories, int i)
    {
        var category = categories.GetArrayElementAtIndex(i);
        var prefix   = category.FindPropertyRelative("prefix");
        var entries  = category.FindPropertyRelative("entries");

        string catID = $"cat_{i}";
        _foldouts.TryAdd(catID, true);

        // Header row
        EditorGUILayout.BeginHorizontal();

        _foldouts[catID] = EditorGUILayout.Foldout(_foldouts[catID],
            GUIContent.none, true);

        // Inline editable prefix
        prefix.stringValue = EditorGUILayout.TextField(prefix.stringValue,
            EditorStyles.boldLabel, GUILayout.ExpandWidth(true));

        EditorGUILayout.LabelField($"{entries.arraySize} entries",
            EditorStyles.miniLabel, GUILayout.Width(60));

        if (GUILayout.Button("Add", EditorStyles.miniButton, GUILayout.Width(34)))
            AddEmptyEntry(entries);

        if (GUILayout.Button("Import", EditorStyles.miniButton, GUILayout.Width(46)))
            BulkImport(entries);

        if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(20)))
        {
            if (EditorUtility.DisplayDialog("Remove Category",
                $"Remove category \"{prefix.stringValue}\" and all its entries?", "Remove", "Cancel"))
            {
                categories.DeleteArrayElementAtIndex(i);
                EditorGUILayout.EndHorizontal();
                return true;
            }
        }

        EditorGUILayout.EndHorizontal();

        if (!_foldouts[catID])
        {
            EditorGUILayout.Space(2);
            return false;
        }

        EditorGUI.indentLevel++;

        // Drop area
        DrawDropArea(entries);

        // Entries
        bool broken = false;
        for (int j = 0; j < entries.arraySize; j++)
        {
            if (DrawEntry(entries, prefix.stringValue, i, j))
            {
                broken = true;
                break;
            }
        }

        if (!broken && entries.arraySize == 0)
            EditorGUILayout.HelpBox("No clips. Drag clips here or press Add / Import.", MessageType.None);

        EditorGUI.indentLevel--;
        EditorGUILayout.Space(6);
        return false;
    }

    // ─── Entry ───────────────────────────────────────────────────────────────

    // Returns true if entry was deleted.
    private bool DrawEntry(SerializedProperty entries, string prefix, int catIdx, int j)
    {
        var entry    = entries.GetArrayElementAtIndex(j);
        var key      = entry.FindPropertyRelative("key");
        var clip     = entry.FindPropertyRelative("clip");
        var volume   = entry.FindPropertyRelative("volume");
        var pitch    = entry.FindPropertyRelative("pitch");
        var random   = entry.FindPropertyRelative("randomizePitch");
        var variance = entry.FindPropertyRelative("pitchVariance");
        var spatial  = entry.FindPropertyRelative("spatialConfig");

        string entryID  = $"entry_{catIdx}_{j}";
        string fullKey  = $"{prefix}_{key.stringValue}";
        bool   isEmpty  = string.IsNullOrEmpty(key.stringValue);
        bool   isDupe   = !isEmpty && _duplicateFullKeys.Contains(fullKey);

        _foldouts.TryAdd(entryID, false);

        // ── Collapsed header row ──────────────────────────────────────────────
        EditorGUILayout.BeginHorizontal();

        _foldouts[entryID] = EditorGUILayout.Foldout(_foldouts[entryID],
            isEmpty ? "(empty key)" : key.stringValue, true);

        // Clip field — always visible in the row
        EditorGUILayout.PropertyField(clip, GUIContent.none, GUILayout.Width(160));

        // Preview button
        if (clip.objectReferenceValue != null &&
            GUILayout.Button("▶", EditorStyles.miniButton, GUILayout.Width(22)))
            PlayPreview((AudioClip)clip.objectReferenceValue);

        // Delete button
        if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(20)))
        {
            entries.DeleteArrayElementAtIndex(j);
            EditorGUILayout.EndHorizontal();
            return true;
        }

        EditorGUILayout.EndHorizontal();

        // Inline validation warnings
        if (isEmpty)
            EditorGUILayout.HelpBox("Key is empty.", MessageType.Warning);
        else if (isDupe)
            EditorGUILayout.HelpBox($"Duplicate key: \"{fullKey}\"", MessageType.Warning);

        // ── Expanded fields ───────────────────────────────────────────────────
        if (_foldouts[entryID])
        {
            EditorGUI.indentLevel++;

            EditorGUILayout.PropertyField(key);
            EditorGUILayout.PropertyField(volume);
            var bus = entry.FindPropertyRelative("bus");
            EditorGUILayout.PropertyField(bus); 
            EditorGUILayout.Slider(pitch, 0.5f, 2f, "Pitch");
            EditorGUILayout.PropertyField(random, new GUIContent("Randomize Pitch"));
            if (random.boolValue)
                EditorGUILayout.PropertyField(variance, new GUIContent("Pitch Variance"));
            EditorGUILayout.PropertyField(spatial, new GUIContent("Spatial Config"), true);

            EditorGUI.indentLevel--;
            EditorGUILayout.Space(2);
        }

        return false;
    }

    // ─── Drop area ───────────────────────────────────────────────────────────

    private void DrawDropArea(SerializedProperty entries)
    {
        Rect drop = GUILayoutUtility.GetRect(0, 24, GUILayout.ExpandWidth(true));
        GUI.Box(drop, "Drop clips here", EditorStyles.helpBox);

        var evt = Event.current;
        if ((evt.type == EventType.DragUpdated || evt.type == EventType.DragPerform)
            && drop.Contains(evt.mousePosition))
        {
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (evt.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                foreach (var obj in DragAndDrop.objectReferences)
                    if (obj is AudioClip c) AddEntry(entries, c.name, c);
            }
            evt.Use();
        }
    }

    // ─── Bulk import ─────────────────────────────────────────────────────────

    private void BulkImport(SerializedProperty entries)
    {
        string folder = EditorUtility.OpenFolderPanel("Select Audio Folder", "Assets", "");
        if (string.IsNullOrEmpty(folder)) return;

        string[] exts = { "*.wav", "*.mp3", "*.ogg", "*.aiff", "*.aif" };
        var files = exts
            .SelectMany(e => Directory.GetFiles(folder, e, SearchOption.TopDirectoryOnly))
            .ToArray();

        if (files.Length == 0)
        {
            EditorUtility.DisplayDialog("Bulk Import", "No audio files found in that folder.", "OK");
            return;
        }

        var existing = new HashSet<string>();
        for (int k = 0; k < entries.arraySize; k++)
        {
            string ek = entries.GetArrayElementAtIndex(k)
                .FindPropertyRelative("key").stringValue;
            if (!string.IsNullOrEmpty(ek)) existing.Add(ek);
        }

        int imported = 0, skipped = 0;
        foreach (string file in files)
        {
            string rel = "Assets" + file.Replace(
                Application.dataPath.Replace('/', Path.DirectorySeparatorChar), "")
                .Replace(Path.DirectorySeparatorChar, '/');
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(rel);
            if (clip == null || existing.Contains(clip.name)) { skipped++; continue; }
            AddEntry(entries, clip.name, clip);
            existing.Add(clip.name);
            imported++;
        }

        EditorUtility.DisplayDialog("Bulk Import",
            $"Imported {imported}, skipped {skipped} (not found or duplicate).", "OK");
    }

    // ─── Helpers ─────────────────────────────────────────────────────────────

    private void AddEmptyCategory(SerializedProperty categories)
    {
        int idx = categories.arraySize;
        categories.InsertArrayElementAtIndex(idx);
        var cat = categories.GetArrayElementAtIndex(idx);
        cat.FindPropertyRelative("prefix").stringValue = "new_category";
        cat.FindPropertyRelative("entries").ClearArray();
        serializedObject.ApplyModifiedProperties();
    }

    private void AddEmptyEntry(SerializedProperty entries)
    {
        AddEntry(entries, "", null);
    }

    private void AddEntry(SerializedProperty entries, string key, AudioClip clip)
    {
        int idx = entries.arraySize;
        entries.InsertArrayElementAtIndex(idx);
        var e = entries.GetArrayElementAtIndex(idx);
        e.FindPropertyRelative("key").stringValue           = key;
        e.FindPropertyRelative("clip").objectReferenceValue = clip;
        e.FindPropertyRelative("volume").floatValue         = 1f;
        e.FindPropertyRelative("pitch").floatValue          = 1f;
        e.FindPropertyRelative("randomizePitch").boolValue  = false;
        e.FindPropertyRelative("pitchVariance").floatValue  = 0.05f;
    }

    private void RebuildDuplicateSet(SerializedProperty categories)
    {
        var seen = new Dictionary<string, int>();
        _duplicateFullKeys = new HashSet<string>();

        for (int i = 0; i < categories.arraySize; i++)
        {
            var cat     = categories.GetArrayElementAtIndex(i);
            string pre  = cat.FindPropertyRelative("prefix").stringValue;
            var entries = cat.FindPropertyRelative("entries");

            for (int j = 0; j < entries.arraySize; j++)
            {
                string k = entries.GetArrayElementAtIndex(j)
                    .FindPropertyRelative("key").stringValue;
                if (string.IsNullOrEmpty(k)) continue;

                string full = $"{pre}_{k}";
                if (seen.ContainsKey(full)) _duplicateFullKeys.Add(full);
                else seen[full] = 1;
            }
        }
    }

    private void PlayPreview(AudioClip clip)
    {
        if (!clip) return;
        var util   = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        var method = util?.GetMethod("PlayPreviewClip",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public,
            null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
        method?.Invoke(null, new object[] { clip, 0, false });
    }
}
#endif
