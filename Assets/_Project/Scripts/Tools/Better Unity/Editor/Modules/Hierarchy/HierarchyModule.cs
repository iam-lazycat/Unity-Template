using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace LazyCat.BetterUnity
{
    [InitializeOnLoad]
    public static class HierarchyModule
    {
        const float IconSz     = 14f;
        const float IconGap    = 1f;
        const float ToggleW    = 16f;
        const float SettingsSz = 13f;

        // Approximate Unity dark-theme background color used to erase Unity's
        // default label/icon before we draw ours.
        static readonly Color EditorBg = new Color(0.219f, 0.219f, 0.219f, 1f);

        static readonly (Type type, string icon)[] ComponentIconMap =
        {
            (typeof(Camera),                      "d_Camera Icon"),
            (typeof(Light),                       "d_Light Icon"),
            (typeof(ReflectionProbe),             "d_ReflectionProbe Icon"),
            (typeof(Rigidbody),                   "d_Rigidbody Icon"),
            (typeof(Rigidbody2D),                 "d_Rigidbody2D Icon"),
            (typeof(Collider),                    "d_BoxCollider Icon"),
            (typeof(Collider2D),                  "d_BoxCollider2D Icon"),
            (typeof(CharacterController),         "d_CharacterController Icon"),
            (typeof(AudioSource),                 "d_AudioSource Icon"),
            (typeof(AudioListener),               "d_AudioListener Icon"),
            (typeof(Animator),                    "d_Animator Icon"),
            (typeof(Animation),                   "d_Animation Icon"),
            (typeof(Canvas),                      "d_Canvas Icon"),
            (typeof(ParticleSystem),              "d_ParticleSystem Icon"),
            (typeof(MeshRenderer),                "d_MeshRenderer Icon"),
            (typeof(SkinnedMeshRenderer),         "d_SkinnedMeshRenderer Icon"),
            (typeof(SpriteRenderer),              "d_SpriteRenderer Icon"),
            (typeof(LineRenderer),                "d_LineRenderer Icon"),
            (typeof(TrailRenderer),               "d_TrailRenderer Icon"),
            (typeof(LODGroup),                    "d_LODGroup Icon"),
            (typeof(UnityEngine.AI.NavMeshAgent), "d_NavMeshAgent Icon"),
            (typeof(MonoBehaviour),               "d_cs Script Icon"),
        };

        // Key caches — keyed by instanceID (int) for maximum compatibility.
        // EntityId-based caching is handled separately when the new API is available.
        static readonly Dictionary<int, string>      _keyCache  = new();
        static readonly Dictionary<int, Texture2D[]> _iconCache = new();

        static float     _lastRowY = float.MinValue;
        static int       _rowIndex = 0;
        static Texture2D _gradTex;

        // ── Constructor / callback registration ─────────────────────────
        static HierarchyModule()
        {
            // Primary: always register the legacy int callback — works on ALL Unity versions.
#pragma warning disable CS0618
            EditorApplication.hierarchyWindowItemOnGUI -= OnItemLegacy;
            EditorApplication.hierarchyWindowItemOnGUI += OnItemLegacy;
#pragma warning restore CS0618

            EditorApplication.hierarchyChanged += InvalidateCaches;
        }

        // Legacy callback — works on Unity 2020–6.x
#pragma warning disable CS0618
        static void OnItemLegacy(int instanceId, Rect r)
        {
            var go = EditorUtility.InstanceIDToObject(instanceId) as GameObject;
            if (go != null) OnItem(instanceId, r, go);
        }
#pragma warning restore CS0618

        // ── Cache helpers ────────────────────────────────────────────────
        public static void InvalidateCaches()
        {
            _keyCache.Clear();
            _iconCache.Clear();
        }

        public static string GetKey(GameObject go)
        {
            int id = go.GetInstanceID();
            if (_keyCache.TryGetValue(id, out var k)) return k;
            k = go.scene.path + "|" + GetPath(go.transform);
            _keyCache[id] = k;
            return k;
        }

        static string GetPath(Transform t) =>
            t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;

        // ── Main per-row callback ────────────────────────────────────────
        static void OnItem(int instanceId, Rect r, GameObject go)
        {
            if (!BetterUnityPrefs.HierarchyEnabled) return;

            bool repaint = Event.current.type == EventType.Repaint;
            bool hover   = r.Contains(Event.current.mousePosition);

            if (repaint)
            {
                // Reset row zebra counter whenever rows restart from top
                if (r.y <= _lastRowY) _rowIndex = 0;
                _lastRowY = r.y;
                _rowIndex++;
            }

            var  data     = HierarchyStorage.DB.Get(GetKey(go));
            bool isHeader = data != null && data.style == HierarchyItemStyle.Header;

            if (repaint)
            {
                if (isHeader)
                {
                    DrawHeaderBG(r, go, data);
                }
                else
                {
                    if (BetterUnityPrefs.HierarchyZebraEnabled && _rowIndex % 2 == 0)
                        EditorGUI.DrawRect(new Rect(0, r.y, EditorGUIUtility.currentViewWidth, r.height),
                            BetterUnityPrefs.HierarchyZebraColor);

                    if (BetterUnityPrefs.HierarchyLinesEnabled)
                        DrawLines(r, go);

                    if (BetterUnityPrefs.HierarchyDimInactiveEnabled && !go.activeSelf)
                        EditorGUI.DrawRect(new Rect(0, r.y, EditorGUIUtility.currentViewWidth, r.height),
                            new Color(0f, 0f, 0f, 0.28f));
                }
            }

            float rightX = r.xMax;

            if (BetterUnityPrefs.HierarchyActiveToggleEnabled)
            {
                rightX -= ToggleW + 2f;
                HandleActiveToggle(new Rect(rightX, r.y, ToggleW, r.height), go);
            }

            var settingsR = new Rect(rightX - SettingsSz - 2f,
                                     r.y + (r.height - SettingsSz) * 0.5f,
                                     SettingsSz, SettingsSz);
            rightX -= SettingsSz + 3f;

            // Gear icon: only on hover (for both headers and normal rows)
            if (repaint && hover)
                DrawSettingsIcon(settingsR, isHeader);

            if (Event.current.type == EventType.MouseDown
                && settingsR.Contains(Event.current.mousePosition))
            {
                HierarchyHeaderPopup.Open(go);
                Event.current.Use();
            }

            EditorGUIUtility.AddCursorRect(settingsR, MouseCursor.Link);

            if (!isHeader && BetterUnityPrefs.HierarchyComponentIconsEnabled && repaint)
                DrawComponentIcons(r, rightX, go);
        }

        // ── Header rendering ─────────────────────────────────────────────
        // Unity 6 row layout (drawn in this order):
        //   1. Foldout expand arrow  → lives LEFT of r.x in the indent gutter
        //   2. Object type icon      → at [r.x … r.x+r.height]
        //   3. Label text            → at [r.x+r.height … r.xMax]
        //   4. OUR CALLBACK FIRES
        //   5. Visibility/lock toggles → drawn by Unity AFTER us, RIGHT of r.xMax on hover
        //
        // We draw our background across [r.x … r.xMax] — this naturally overwrites
        // Unity's label text. We also draw a same-colored rect over just the tiny
        // icon cell so the default object icon is hidden. We never touch anything
        // outside [r.x … r.xMax] so the expand arrow and right-side toggles are safe.
        static void DrawHeaderBG(Rect r, GameObject go, HierarchyItemData data)
        {
            float colorX = r.x;
            float rowEnd = r.xMax;
            float colorW = rowEnd - colorX;

            // ── 1. Color background across [r.x … r.xMax] ────────────────
            if (data.colorMode == HierarchyColorMode.Solid)
            {
                EditorGUI.DrawRect(new Rect(colorX, r.y, colorW, r.height), data.color);
            }
            else if (data.colorMode == HierarchyColorMode.Gradient)
            {
                float solidW = colorW * Mathf.Clamp01(data.gradientStart);
                float fadeW  = colorW - solidW;
                Color solidC = data.color;
                Color fadeC  = new Color(solidC.r, solidC.g, solidC.b, 0f);
                if (solidW > 0)
                    EditorGUI.DrawRect(new Rect(colorX, r.y, solidW, r.height), solidC);
                if (fadeW > 0)
                    DrawGradientRect(new Rect(colorX + solidW, r.y, fadeW, r.height), solidC, fadeC);
            }
            else // None — paint editor bg to cover Unity's label text
            {
                EditorGUI.DrawRect(new Rect(colorX, r.y, colorW, r.height), EditorBg);
            }

            // ── 2. Erase the small icon cell [r.x … r.x+r.height] ────────
            // Unity draws its default game-object type icon here. We cover it with
            // the header colour (or EditorBg for None mode) so it vanishes cleanly.
            Color iconCellColor = (data.colorMode == HierarchyColorMode.Solid)
                ? data.color
                : (data.colorMode == HierarchyColorMode.None ? EditorBg : data.color);
            EditorGUI.DrawRect(new Rect(colorX, r.y, r.height, r.height), iconCellColor);

            // ── 3. User-chosen icon ───────────────────────────────────────
            Texture2D iconTex = null;
            if (!string.IsNullOrEmpty(data.customIconGuid))
            {
                string p = AssetDatabase.GUIDToAssetPath(data.customIconGuid);
                if (!string.IsNullOrEmpty(p))
                    iconTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            }
            else if (!string.IsNullOrEmpty(data.icon))
            {
                var ic = EditorGUIUtility.IconContent(data.icon);
                if (ic?.image != null) iconTex = (Texture2D)ic.image;
            }

            float iconW = 0f;
            if (iconTex != null)
            {
                float sz = r.height - 4f;
                GUI.DrawTexture(new Rect(colorX + 2f, r.y + 2f, sz, sz),
                    iconTex, ScaleMode.ScaleToFit, true);
                iconW = sz + 4f;
            }

            // ── 4. Label ──────────────────────────────────────────────────
            Color bgOpaque = data.colorMode == HierarchyColorMode.None
                ? EditorBg
                : new Color(data.color.r, data.color.g, data.color.b, 1f);
            float lum     = 0.299f * bgOpaque.r + 0.587f * bgOpaque.g + 0.114f * bgOpaque.b;
            Color textCol = lum > 0.55f ? new Color(0.08f, 0.08f, 0.08f) : Color.white;

            string displayName = data.uppercase ? go.name.ToUpper() : go.name;

            TextAnchor anchor;
            switch (data.textAlignment)
            {
                case HierarchyTextAlignment.Left:  anchor = TextAnchor.MiddleLeft;  break;
                case HierarchyTextAlignment.Right: anchor = TextAnchor.MiddleRight; break;
                default:                           anchor = TextAnchor.MiddleCenter; break;
            }

            int fs = data.fontSize > 0 ? data.fontSize
                   : (EditorStyles.boldLabel.fontSize > 0 ? EditorStyles.boldLabel.fontSize : 12);

            float labelX = (anchor == TextAnchor.MiddleLeft) ? (colorX + iconW + 2f) : colorX;
            float labelW = rowEnd - labelX;

            GUI.Label(new Rect(labelX, r.y, labelW, r.height), displayName,
                new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = anchor,
                    fontSize  = fs,
                    normal    = { textColor = textCol },
                    hover     = { textColor = textCol },
                    padding   = new RectOffset(4, 4, 0, 0),
                });
        }

        // Smooth left→right gradient using a bilinear 2-pixel texture.
        // EditorGUI.DrawRect does not support alpha-blended rects properly for gradients,
        // so we use GUI.DrawTexture which does blend against whatever is underneath.
        static void DrawGradientRect(Rect rect, Color left, Color right)
        {
            if (_gradTex == null)
            {
                _gradTex = new Texture2D(2, 1, TextureFormat.RGBA32, false)
                {
                    wrapMode   = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags  = HideFlags.HideAndDontSave,
                };
            }
            _gradTex.SetPixel(0, 0, left);
            _gradTex.SetPixel(1, 0, right);
            _gradTex.Apply(false);
            // DrawTexture blends the texture onto whatever EditorGUI.DrawRect painted below
            GUI.DrawTexture(rect, _gradTex, ScaleMode.StretchToFill, true);
        }

        // ── Hierarchy lines ──────────────────────────────────────────────
        static void DrawLines(Rect r, GameObject go)
        {
            int realDepth = 0;
            for (Transform p = go.transform.parent; p != null; p = p.parent) realDepth++;
            if (realDepth == 0) return;

            float indentW = BetterUnityPrefs.HierarchyIndentWidth;
            Color col     = BetterUnityPrefs.HierarchyLineColor;
            float midY    = r.y + r.height * 0.5f;
            float ownX    = r.x - indentW - 10f;

            bool isLast = go.transform.parent != null &&
                          go.transform.GetSiblingIndex() == go.transform.parent.childCount - 1;

            EditorGUI.DrawRect(new Rect(ownX, r.y, 1f, isLast ? r.height * 0.5f + 1f : r.height), col);
            EditorGUI.DrawRect(new Rect(ownX + 1f, midY, indentW * 0.28f, 1f), col);

            Transform ancestor = go.transform.parent;
            for (int steps = 1; steps < realDepth; steps++)
            {
                if (ancestor == null) break;
                ancestor = ancestor.parent;
                if (ancestor == null) break;

                float ancX = ownX - steps * indentW;

                bool ancIsLast;
                if (ancestor.parent != null)
                    ancIsLast = ancestor.GetSiblingIndex() == ancestor.parent.childCount - 1;
                else
                    ancIsLast = ancestor.GetSiblingIndex() >= ancestor.gameObject.scene.rootCount - 1;

                if (!ancIsLast)
                    EditorGUI.DrawRect(new Rect(ancX, r.y, 1f, r.height), col);
            }
        }

        static void HandleActiveToggle(Rect r, GameObject go)
        {
            var toggleR = new Rect(r.x, r.y + (r.height - 14f) * 0.5f, 14f, 14f);

            if (Event.current.type == EventType.MouseDown
                && toggleR.Contains(Event.current.mousePosition))
            {
                Undo.RecordObject(go, "Toggle Active");
                go.SetActive(!go.activeSelf);
                Event.current.Use();
            }

            if (Event.current.type == EventType.Repaint)
                EditorGUI.Toggle(toggleR, go.activeSelf);
        }

        static void DrawSettingsIcon(Rect r, bool isHeader)
        {
            var ic = EditorGUIUtility.IconContent("d_SettingsIcon");
            if (ic?.image == null) return;
            var prev  = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, isHeader ? 0.85f : 0.5f);
            GUI.DrawTexture(r, (Texture2D)ic.image, ScaleMode.ScaleToFit, true);
            GUI.color = prev;
        }

        static void DrawComponentIcons(Rect r, float rightEdge, GameObject go)
        {
            var icons = GetComponentIcons(go);
            if (icons.Length == 0) return;
            float opacity = BetterUnityPrefs.HierarchyIconOpacity;
            float x       = rightEdge;
            for (int i = icons.Length - 1; i >= 0; i--)
            {
                x -= IconSz + IconGap;
                if (x < r.x + 80f) break;
                var prev  = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, opacity);
                GUI.DrawTexture(new Rect(x, r.y + (r.height - IconSz) * 0.5f, IconSz, IconSz),
                    icons[i], ScaleMode.ScaleToFit, true);
                GUI.color = prev;
            }
        }

        static Texture2D[] GetComponentIcons(GameObject go)
        {
            int id = go.GetInstanceID();
            if (_iconCache.TryGetValue(id, out var cached)) return cached;

            var comps = go.GetComponents<Component>();
            var list  = new List<Texture2D>();
            int cap   = BetterUnityPrefs.HierarchyIconCap;

            foreach (var comp in comps)
            {
                if (list.Count >= cap) break;

                if (comp == null)
                {
                    var warn = EditorGUIUtility.IconContent("console.warnicon.sml");
                    if (warn?.image is Texture2D wt) list.Add(wt);
                    continue;
                }

                var type = comp.GetType();
                if (type == typeof(Transform) || type == typeof(RectTransform)) continue;

                string iconName = null;
                foreach (var (mapType, mapIcon) in ComponentIconMap)
                {
                    if (mapType.IsAssignableFrom(type)) { iconName = mapIcon; break; }
                }
                if (iconName == null) continue;

                var content = EditorGUIUtility.IconContent(iconName);
                if (content?.image is Texture2D tex) list.Add(tex);
            }

            var arr = list.ToArray();
            _iconCache[id] = arr;
            return arr;
        }
    }
}
