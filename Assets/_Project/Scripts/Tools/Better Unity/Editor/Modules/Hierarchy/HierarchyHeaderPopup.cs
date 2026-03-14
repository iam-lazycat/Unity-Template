using UnityEditor;
using UnityEngine;

namespace LazyCat.BetterUnity
{
    public class HierarchyHeaderPopup : EditorWindow
    {
        // ── State ─────────────────────────────────────────────────────────
        static GameObject _target;
        static string     _key;
        HierarchyItemData _draft;
        HierarchyItemData _lastSnapshot;
        Vector2           _mainScroll;
        bool              _livePreview = true;

        const float W    = 310f;
        const float MinH = 200f;
        const float MaxH = 700f;

        static readonly string[] IconOptions =
        {
            "",
            "d_Favorite",
            "d_console.warnicon.sml",
            "d_console.erroricon.sml",
            "d_console.infoicon.sml",
            "d_SettingsIcon",
            "d_SceneAsset Icon",
            "d_cs Script Icon",
            "d_Camera Icon",
            "d_Light Icon",
            "d_Rigidbody Icon",
            "d_AudioSource Icon",
            "d_Animator Icon",
            "d_ParticleSystem Icon",
            "d_Canvas Icon",
            "d_Folder Icon",
            "d_GameObject Icon",
            "d_Prefab Icon",
            "d_FilterByType",
            "d_TransformTool",
            "d_NavMeshAgent Icon",
            "sv_icon_dot0_sml",
            "sv_icon_dot3_sml",
            "sv_icon_dot6_sml",
            "sv_icon_dot9_sml",
            "sv_icon_dot11_sml",
        };

        // ── Open ──────────────────────────────────────────────────────────
        public static void Open(GameObject go)
        {
            _target = go;
            _key    = HierarchyModule.GetKey(go);

            var w = GetWindow<HierarchyHeaderPopup>(true, "Object Style", true);
            w.minSize = new Vector2(W, MinH);
            w.maxSize = new Vector2(W, MaxH);

            HierarchyStorage.Load();
            var existing   = HierarchyStorage.DB.Get(_key);
            w._draft       = existing != null ? Clone(existing) : new HierarchyItemData { key = _key };
            w._lastSnapshot = Clone(w._draft);
            w._livePreview  = true;
            w.ShowUtility();
        }

        // ── Clone helper ──────────────────────────────────────────────────
        static HierarchyItemData Clone(HierarchyItemData src)
        {
            return new HierarchyItemData
            {
                key            = src.key,
                style          = src.style,
                color          = src.color,
                colorMode      = src.colorMode,
                gradientStart  = src.gradientStart,
                icon           = src.icon,
                customIconGuid = src.customIconGuid,
                note           = src.note,
                textAlignment  = src.textAlignment,
                fontSize       = src.fontSize,
                uppercase      = src.uppercase,
            };
        }

        // ── Content height (for smart scroll) ────────────────────────────
        float GetContentHeight()
        {
            float y = 8f;
            y += 18 + 30; // Style label + grid

            if (_draft.style == HierarchyItemStyle.Header)
            {
                y += 9 + 18 + 26; // Background: divider + label + mode buttons
                if (_draft.colorMode != HierarchyColorMode.None)
                {
                    y += 26; // color picker
                    if (_draft.colorMode == HierarchyColorMode.Gradient)
                        y += 22; // fade start slider
                }
                y += 9 + 18 + 26 + 26 + 26; // Text: divider + label + alignment + fontSize + uppercase
                y += 9 + 18 + 20;            // Icon: divider + label + padding

                const int   cols = 7;
                const float isz  = 26f;
                const float igap = 3f;
                int slots = IconOptions.Length + 1;
                y += Mathf.CeilToInt((float)slots / cols) * (isz + igap) + 10;
            }

            y += 9 + 18 + 56 + 8; // Note: divider + label + textarea + pad
            return y;
        }

        // ── OnGUI ─────────────────────────────────────────────────────────
        void OnGUI()
        {
            float toolbarH = EditorStyles.toolbar.fixedHeight;
            float footerH  = 36f;
            const float pad = 10f;

            // Toolbar
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(_target != null ? _target.name : "Object Style", EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // Scroll / group setup
            float bodyH       = position.height - toolbarH - footerH;
            float contentH    = GetContentHeight();
            bool  needsScroll = contentH > bodyH;
            float fw          = position.width - pad * 2f - (needsScroll ? 16f : 2f);

            Rect bodyRect    = new Rect(0, toolbarH, position.width, bodyH);
            Rect contentRect = new Rect(0, 0, position.width - (needsScroll ? 16f : 0f), contentH);

            if (needsScroll)
                _mainScroll = GUI.BeginScrollView(bodyRect, _mainScroll, contentRect);
            else
            {
                GUI.BeginGroup(bodyRect);
                _mainScroll = Vector2.zero;
            }

            float y = 8f;

            // ── Style ─────────────────────────────────────────────────────
            SectionLabel(ref y, pad, fw, "Style");
            int nxtStyle = GUI.SelectionGrid(new Rect(pad, y, fw, 22), (int)_draft.style,
                new[] { "Default", "Header" }, 2, EditorStyles.miniButton);
            if (nxtStyle != (int)_draft.style)
                _draft.style = (HierarchyItemStyle)nxtStyle;
            y += 30;

            if (_draft.style == HierarchyItemStyle.Header)
            {
                // ── Background ────────────────────────────────────────────
                Divider(ref y, pad, fw);
                SectionLabel(ref y, pad, fw, "Background");

                int nxtMode = GUI.SelectionGrid(new Rect(pad, y, fw, 22), (int)_draft.colorMode,
                    new[] { "Solid", "Gradient", "None" }, 3, EditorStyles.miniButton);
                if (nxtMode != (int)_draft.colorMode)
                    _draft.colorMode = (HierarchyColorMode)nxtMode;
                y += 26;

                if (_draft.colorMode != HierarchyColorMode.None)
                {
                    _draft.color = EditorGUI.ColorField(new Rect(pad, y, fw, 18), _draft.color);
                    y += 26;

                    if (_draft.colorMode == HierarchyColorMode.Gradient)
                    {
                        RowLabel(pad, y, "Fade Start");
                        _draft.gradientStart = EditorGUI.Slider(
                            new Rect(pad + 76, y, fw - 76, 18),
                            _draft.gradientStart, 0f, 1f);
                        y += 22;
                    }
                }

                // ── Text ──────────────────────────────────────────────────
                Divider(ref y, pad, fw);
                SectionLabel(ref y, pad, fw, "Text");

                RowLabel(pad, y, "Alignment");
                int nxtAlign = GUI.SelectionGrid(
                    new Rect(pad + 76, y, fw - 76, 18),
                    (int)_draft.textAlignment,
                    new[] { "Left", "Center", "Right" }, 3, EditorStyles.miniButton);
                if (nxtAlign != (int)_draft.textAlignment)
                    _draft.textAlignment = (HierarchyTextAlignment)nxtAlign;
                y += 26;

                RowLabel(pad, y, "Font Size");
                int defaultSz = EditorStyles.boldLabel.fontSize > 0 ? EditorStyles.boldLabel.fontSize : 12;
                int rawSize   = _draft.fontSize > 0 ? _draft.fontSize : defaultSz;
                int newSize   = EditorGUI.IntSlider(new Rect(pad + 76, y, fw - 76, 18), rawSize, 8, 22);
                _draft.fontSize = (newSize == defaultSz) ? 0 : newSize;
                y += 26;

                RowLabel(pad, y, "Uppercase");
                _draft.uppercase = EditorGUI.Toggle(new Rect(pad + 76, y, 18, 18), _draft.uppercase);
                y += 26;

                // ── Icon ──────────────────────────────────────────────────
                Divider(ref y, pad, fw);
                SectionLabel(ref y, pad, fw, "Icon");

                const int   cols = 7;
                const float sz   = 26f;
                const float gap  = 3f;
                int totalSlots = IconOptions.Length + 1;

                Texture2D curCustom = null;
                if (!string.IsNullOrEmpty(_draft.customIconGuid))
                {
                    string cp = AssetDatabase.GUIDToAssetPath(_draft.customIconGuid);
                    if (!string.IsNullOrEmpty(cp))
                        curCustom = AssetDatabase.LoadAssetAtPath<Texture2D>(cp);
                }

                for (int i = 0; i < totalSlots; i++)
                {
                    int  col    = i % cols;
                    int  row    = i / cols;
                    Rect cellR  = new Rect(pad + col * (sz + gap), y + row * (sz + gap), sz, sz);
                    bool isPlus = (i == totalSlots - 1);

                    if (isPlus)
                    {
                        if (!string.IsNullOrEmpty(_draft.customIconGuid))
                            EditorGUI.DrawRect(cellR, new Color(0.24f, 0.37f, 0.58f, 0.55f));

                        GUIContent plusBtn = curCustom != null
                            ? new GUIContent(curCustom, "Custom icon (click to change)")
                            : new GUIContent("+", "Upload custom icon");

                        if (GUI.Button(cellR, plusBtn, curCustom != null ? GUIStyle.none : EditorStyles.miniLabel))
                            EditorGUIUtility.ShowObjectPicker<Texture2D>(curCustom, false, "",
                                GUIUtility.GetControlID(FocusType.Passive));
                    }
                    else
                    {
                        string iconName = IconOptions[i];
                        bool   isSel    = string.IsNullOrEmpty(_draft.customIconGuid)
                                       && _draft.icon == iconName;

                        if (isSel)
                            EditorGUI.DrawRect(cellR, new Color(0.24f, 0.37f, 0.58f, 0.55f));

                        if (string.IsNullOrEmpty(iconName))
                        {
                            if (GUI.Button(cellR, new GUIContent("–", "No icon"), EditorStyles.miniLabel))
                            {
                                _draft.icon           = "";
                                _draft.customIconGuid = "";
                            }
                        }
                        else
                        {
                            var        ic  = EditorGUIUtility.IconContent(iconName);
                            GUIContent btn = ic?.image != null
                                ? new GUIContent(ic.image, iconName)
                                : new GUIContent("?", iconName);
                            if (GUI.Button(cellR, btn, GUIStyle.none))
                            {
                                _draft.icon           = iconName;
                                _draft.customIconGuid = "";
                            }
                        }
                    }
                }

                if (Event.current.commandName == "ObjectSelectorUpdated")
                {
                    var picked = EditorGUIUtility.GetObjectPickerObject() as Texture2D;
                    if (picked != null)
                    {
                        _draft.customIconGuid = AssetDatabase.AssetPathToGUID(
                            AssetDatabase.GetAssetPath(picked));
                        _draft.icon = "";
                        Repaint();
                    }
                }
                if (Event.current.commandName == "ObjectSelectorClosed")
                {
                    var picked = EditorGUIUtility.GetObjectPickerObject() as Texture2D;
                    if (picked != null)
                    {
                        _draft.customIconGuid = AssetDatabase.AssetPathToGUID(
                            AssetDatabase.GetAssetPath(picked));
                        _draft.icon = "";
                    }
                    Repaint();
                }

                int gridRows = Mathf.CeilToInt((float)totalSlots / cols);
                y += gridRows * (sz + gap) + 10;
            }

            // ── Note ──────────────────────────────────────────────────────
            Divider(ref y, pad, fw);
            SectionLabel(ref y, pad, fw, "Note");
            _draft.note = EditorGUI.TextArea(new Rect(pad, y, fw, 48), _draft.note);
            y += 56;

            if (needsScroll)
                GUI.EndScrollView();
            else
                GUI.EndGroup();

            // ── Live preview: detect any change and push to hierarchy ─────
            if (_livePreview && Event.current.type == EventType.Repaint && !DraftsEqual(_draft, _lastSnapshot))
            {
                _lastSnapshot = Clone(_draft);
                CommitSilent();
            }

            // ── Footer ────────────────────────────────────────────────────
            float footerY = position.height - footerH;
            EditorGUI.DrawRect(new Rect(0, footerY, position.width, 1), new Color(0.1f, 0.1f, 0.12f));

            // Live preview toggle (far left)
            bool newLive = EditorGUI.ToggleLeft(
                new Rect(8, footerY + 9, 102, 18),
                "Live Preview", _livePreview, EditorStyles.miniLabel);
            if (newLive != _livePreview)
                _livePreview = newLive;

            // Reset (middle)
            if (GUI.Button(new Rect(114, footerY + 7, 52, 22), "Reset", EditorStyles.miniButton))
            {
                HierarchyStorage.DB.Remove(_key);
                HierarchyStorage.Save();
                HierarchyModule.InvalidateCaches();
                EditorApplication.RepaintHierarchyWindow();
                _draft        = new HierarchyItemData { key = _key };
                _lastSnapshot = Clone(_draft);
            }

            // Apply (commits, stays open)
            if (GUI.Button(new Rect(position.width - 110, footerY + 7, 52, 22), "Apply", EditorStyles.miniButton))
            {
                CommitSilent();
                _lastSnapshot = Clone(_draft);
            }

            // Close
            if (GUI.Button(new Rect(position.width - 54, footerY + 7, 46, 22), "Close", EditorStyles.miniButton))
            {
                if (!_livePreview)
                    CommitSilent();
                Close();
            }
        }

        // ── Commit without closing ────────────────────────────────────────
        void CommitSilent()
        {
            if (_draft.style == HierarchyItemStyle.Default && string.IsNullOrEmpty(_draft.note))
                HierarchyStorage.DB.Remove(_key);
            else
            {
                var e            = HierarchyStorage.DB.GetOrCreate(_key);
                e.style          = _draft.style;
                e.color          = _draft.color;
                e.colorMode      = _draft.colorMode;
                e.gradientStart  = _draft.gradientStart;
                e.icon           = _draft.icon;
                e.customIconGuid = _draft.customIconGuid;
                e.note           = _draft.note;
                e.textAlignment  = _draft.textAlignment;
                e.fontSize       = _draft.fontSize;
                e.uppercase      = _draft.uppercase;
            }
            HierarchyStorage.Save();
            HierarchyModule.InvalidateCaches();
            EditorApplication.RepaintHierarchyWindow();
        }

        // ── Equality check for live-preview dirty detection ───────────────
        static bool DraftsEqual(HierarchyItemData a, HierarchyItemData b)
        {
            if (a == null || b == null) return a == b;
            return a.style          == b.style
                && a.color          == b.color
                && a.colorMode      == b.colorMode
                && a.gradientStart  == b.gradientStart
                && a.icon           == b.icon
                && a.customIconGuid == b.customIconGuid
                && a.note           == b.note
                && a.textAlignment  == b.textAlignment
                && a.fontSize       == b.fontSize
                && a.uppercase      == b.uppercase;
        }

        // ── UI helpers ────────────────────────────────────────────────────
        static void Divider(ref float y, float pad, float fw)
        {
            EditorGUI.DrawRect(new Rect(pad, y, fw, 1), new Color(0.25f, 0.25f, 0.28f));
            y += 9f;
        }

        static void SectionLabel(ref float y, float pad, float fw, string label)
        {
            GUI.Label(new Rect(pad, y, fw, 16), label, EditorStyles.boldLabel);
            y += 18f;
        }

        static void RowLabel(float pad, float y, string label)
        {
            GUI.Label(new Rect(pad, y, 74f, 18), label, EditorStyles.miniLabel);
        }
    }
}
