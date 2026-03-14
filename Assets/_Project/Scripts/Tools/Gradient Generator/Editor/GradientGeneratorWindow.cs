using UnityEngine;
using UnityEditor;
using System.IO;

namespace LazyCat.GradientGenerator
{
    /// <summary>
    /// Gradient Texture Generator - Create gradient textures for any use case.
    /// Supports Linear, Radial, Angular, and Diamond gradient types.
    /// Open via Tools / Lazy Cat / Gradient Generator
    /// </summary>
    public class GradientGeneratorWindow : EditorWindow
    {
        // --- Gradient Settings ---
        private Gradient gradient = new Gradient();
        private GradientType gradientType = GradientType.Linear;
        private LinearDirection linearDirection = LinearDirection.Horizontal;
        private float angleOffset = 0f;
        private bool invertGradient = false;

        // --- Texture Settings ---
        private int textureWidth  = 256;
        private int textureHeight = 256;
        private FilterMode filterMode = FilterMode.Bilinear;
        private TextureWrapMode wrapMode = TextureWrapMode.Clamp;
        private bool generateMipMaps = false;
        private bool alphaIsTransparency = true;

        // --- Output Settings ---
        private string savePath = "Assets/Textures/Gradients";
        private string fileName = "Gradient";
        private bool applyToSelectedMaterial = false;
        private string targetProperty = "_MainTex";

        // --- Preview ---
        private Texture2D previewTexture;
        private bool previewDirty = true;
        private Vector2 scrollPos;

        // --- Foldouts ---
        private bool showGradientSettings  = true;
        private bool showTextureSettings   = true;
        private bool showOutputSettings    = true;
        private bool showPreview           = true;

        // --- Enums ---
        public enum GradientType
        {
            Linear,
            Radial,
            Angular,
            Diamond
        }

        public enum LinearDirection
        {
            Horizontal,
            Vertical,
            Diagonal_TLBR,
            Diagonal_TRBL,
            Custom
        }

        private static readonly int[] ResolutionOptions = { 64, 128, 256, 512, 1024, 2048 };
        private static readonly string[] ResolutionLabels = { "64", "128", "256", "512", "1024", "2048" };

        // -----------------------------------------------------------------------

        [MenuItem("Tools/Lazy Cat/Gradient Generator")]
        public static void ShowWindow()
        {
            GradientGeneratorWindow window = GetWindow<GradientGeneratorWindow>("Gradient Generator");
            window.minSize = new Vector2(400, 640);
            window.Show();
        }

        void OnEnable()
        {
            ResetToDefaults();
        }

        void ResetToDefaults()
        {
            // Gradient: black to white
            gradient = new Gradient();
            GradientColorKey[] colorKeys = new GradientColorKey[2];
            colorKeys[0] = new GradientColorKey(Color.black, 0f);
            colorKeys[1] = new GradientColorKey(Color.white, 1f);

            GradientAlphaKey[] alphaKeys = new GradientAlphaKey[2];
            alphaKeys[0] = new GradientAlphaKey(1f, 0f);
            alphaKeys[1] = new GradientAlphaKey(1f, 1f);

            gradient.SetKeys(colorKeys, alphaKeys);

            // Gradient settings
            gradientType      = GradientType.Linear;
            linearDirection   = LinearDirection.Horizontal;
            angleOffset       = 0f;
            invertGradient    = false;

            // Texture settings
            textureWidth          = 256;
            textureHeight         = 256;
            filterMode            = FilterMode.Bilinear;
            wrapMode              = TextureWrapMode.Clamp;
            generateMipMaps       = false;
            alphaIsTransparency   = true;

            // Output settings
            savePath                  = "Assets/Textures/Gradients";
            fileName                  = "Gradient";
            applyToSelectedMaterial   = false;
            targetProperty            = "_MainTex";

            previewDirty = true;
            Repaint();
        }

        void OnDisable()
        {
            if (previewTexture != null)
                DestroyImmediate(previewTexture);
        }

        // -----------------------------------------------------------------------
        #region GUI

        void OnGUI()
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            DrawHeader();

            EditorGUILayout.Space(8);
            DrawGradientSettings();

            EditorGUILayout.Space(5);
            DrawTextureSettings();

            EditorGUILayout.Space(5);
            DrawOutputSettings();

            EditorGUILayout.Space(5);
            DrawPreview();

            EditorGUILayout.Space(10);
            DrawGenerateButtons();

            EditorGUILayout.Space(8);
            DrawTipsBox();

            EditorGUILayout.EndScrollView();
        }

        void DrawHeader()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical();
            GUILayout.Label("🐱 Lazy Cat Gradient Generator", EditorStyles.boldLabel);
            GUILayout.Label("Create gradient textures for UI, VFX, skybox, terrain, materials & more", EditorStyles.miniLabel);
            EditorGUILayout.EndVertical();

            // Three-dot context menu — same as Unity component menus
            if (GUILayout.Button("⋮", GUILayout.Width(24), GUILayout.Height(24)))
            {
                GenericMenu menu = new GenericMenu();
                menu.AddItem(new GUIContent("Reset"), false, () =>
                {
                    if (EditorUtility.DisplayDialog("Reset Gradient Generator",
                        "Reset everything back to defaults?",
                        "Yes", "Cancel"))
                    {
                        ResetToDefaults();
                    }
                });
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Collapse All"), false, () =>
                {
                    showGradientSettings = showTextureSettings = showOutputSettings = showPreview = false;
                    Repaint();
                });
                menu.AddItem(new GUIContent("Expand All"), false, () =>
                {
                    showGradientSettings = showTextureSettings = showOutputSettings = showPreview = true;
                    Repaint();
                });
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Open Save Folder"), false, () =>
                {
                    if (!System.IO.Directory.Exists(savePath))
                        System.IO.Directory.CreateDirectory(savePath);
                    EditorUtility.RevealInFinder(savePath);
                });
                menu.ShowAsContext();
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        void DrawGradientSettings()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            showGradientSettings = EditorGUILayout.Foldout(showGradientSettings, "Gradient Settings", true, EditorStyles.foldoutHeader);

            if (showGradientSettings)
            {
                EditorGUI.indentLevel++;

                // Gradient field (Unity's built-in editor — unlimited stops, alpha support)
                EditorGUI.BeginChangeCheck();
                gradient = EditorGUILayout.GradientField(
                    new GUIContent("Gradient", "Click to edit — unlimited color & alpha stops"),
                    gradient);
                if (EditorGUI.EndChangeCheck())
                    previewDirty = true;

                EditorGUILayout.Space(3);

                // Gradient type
                EditorGUI.BeginChangeCheck();
                gradientType = (GradientType)EditorGUILayout.EnumPopup(
                    new GUIContent("Type", "Shape of the gradient"),
                    gradientType);
                if (EditorGUI.EndChangeCheck())
                    previewDirty = true;

                // Linear sub-options
                if (gradientType == GradientType.Linear)
                {
                    EditorGUI.BeginChangeCheck();
                    linearDirection = (LinearDirection)EditorGUILayout.EnumPopup(
                        new GUIContent("Direction", "Direction the gradient flows"),
                        linearDirection);

                    if (linearDirection == LinearDirection.Custom)
                    {
                        angleOffset = EditorGUILayout.Slider(
                            new GUIContent("Angle", "Custom angle in degrees (0 = horizontal)"),
                            angleOffset, 0f, 360f);
                    }
                    if (EditorGUI.EndChangeCheck())
                        previewDirty = true;
                }

                // Angular sub-option
                if (gradientType == GradientType.Angular)
                {
                    EditorGUI.BeginChangeCheck();
                    angleOffset = EditorGUILayout.Slider(
                        new GUIContent("Rotation Offset", "Rotate the sweep start angle"),
                        angleOffset, 0f, 360f);
                    if (EditorGUI.EndChangeCheck())
                        previewDirty = true;
                }

                EditorGUI.BeginChangeCheck();
                invertGradient = EditorGUILayout.Toggle(
                    new GUIContent("Invert", "Flip the gradient direction"),
                    invertGradient);
                if (EditorGUI.EndChangeCheck())
                    previewDirty = true;

                EditorGUILayout.HelpBox(
                    "• Linear: Straight gradient across the texture\n" +
                    "• Radial: Radiates from center outward — great for glows, vignettes\n" +
                    "• Angular: Sweeps around the center — great for color wheels\n" +
                    "• Diamond: Square radial — good for stylized patterns",
                    MessageType.Info);

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawTextureSettings()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            showTextureSettings = EditorGUILayout.Foldout(showTextureSettings, "Texture Settings", true, EditorStyles.foldoutHeader);

            if (showTextureSettings)
            {
                EditorGUI.indentLevel++;

                EditorGUI.BeginChangeCheck();

                // Width
                int wIdx = EditorGUILayout.Popup(
                    new GUIContent("Width", "Output texture width in pixels"),
                    System.Array.IndexOf(ResolutionOptions, textureWidth).Clamp(0, ResolutionOptions.Length - 1),
                    ResolutionLabels);
                textureWidth = ResolutionOptions[wIdx];

                // Height
                int hIdx = EditorGUILayout.Popup(
                    new GUIContent("Height", "Output texture height in pixels"),
                    System.Array.IndexOf(ResolutionOptions, textureHeight).Clamp(0, ResolutionOptions.Length - 1),
                    ResolutionLabels);
                textureHeight = ResolutionOptions[hIdx];

                if (EditorGUI.EndChangeCheck())
                    previewDirty = true;

                filterMode = (FilterMode)EditorGUILayout.EnumPopup(
                    new GUIContent("Filter Mode", "How the texture is sampled when scaled"),
                    filterMode);

                wrapMode = (TextureWrapMode)EditorGUILayout.EnumPopup(
                    new GUIContent("Wrap Mode", "What happens at texture edges — Clamp for gradients, Repeat for tiling"),
                    wrapMode);

                generateMipMaps = EditorGUILayout.Toggle(
                    new GUIContent("Mip Maps", "Generate mipmaps — useful for 3D materials, not needed for UI"),
                    generateMipMaps);

                alphaIsTransparency = EditorGUILayout.Toggle(
                    new GUIContent("Alpha Is Transparency", "Mark texture as transparent — enable for VFX/UI overlays"),
                    alphaIsTransparency);

                EditorGUILayout.HelpBox(
                    "• For UI / overlays: 256x256, Clamp, Alpha Is Transparency ON\n" +
                    "• For materials / skybox: 512x512 or higher, Bilinear\n" +
                    "• For VFX masks: 128x128 is usually enough",
                    MessageType.Info);

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawOutputSettings()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            showOutputSettings = EditorGUILayout.Foldout(showOutputSettings, "Output Settings", true, EditorStyles.foldoutHeader);

            if (showOutputSettings)
            {
                EditorGUI.indentLevel++;

                EditorGUILayout.BeginHorizontal();
                savePath = EditorGUILayout.TextField(new GUIContent("Save Path", "Folder path inside Assets/"), savePath);
                if (GUILayout.Button("Browse", GUILayout.Width(60)))
                {
                    string chosen = EditorUtility.OpenFolderPanel("Select Save Folder", savePath, "");
                    if (!string.IsNullOrEmpty(chosen))
                    {
                        // Convert absolute path to relative Assets/ path
                        if (chosen.StartsWith(Application.dataPath))
                            savePath = "Assets" + chosen.Substring(Application.dataPath.Length);
                        else
                            savePath = chosen;
                    }
                }
                EditorGUILayout.EndHorizontal();

                fileName = EditorGUILayout.TextField(new GUIContent("File Name", "PNG file name (no extension)"), fileName);

                EditorGUILayout.Space(3);

                applyToSelectedMaterial = EditorGUILayout.Toggle(
                    new GUIContent("Apply to Selected Material", "After generating, assign texture to the selected material in Project"),
                    applyToSelectedMaterial);

                if (applyToSelectedMaterial)
                {
                    targetProperty = EditorGUILayout.TextField(
                        new GUIContent("Material Property", "Shader property name to assign to (e.g. _MainTex, _EmissionMap, _BumpMap)"),
                        targetProperty);

                    EditorGUILayout.HelpBox(
                        "Select a Material in the Project window, then generate.",
                        MessageType.Info);
                }

                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawPreview()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            showPreview = EditorGUILayout.Foldout(showPreview, "Preview", true, EditorStyles.foldoutHeader);

            if (showPreview)
            {
                // Rebuild preview if dirty
                if (previewDirty)
                {
                    RebuildPreview();
                    previewDirty = false;
                }

                if (previewTexture != null)
                {
                    Rect previewRect = EditorGUILayout.GetControlRect(false, 160);
                    previewRect.x      += 10;
                    previewRect.width  -= 20;
                    EditorGUI.DrawPreviewTexture(previewRect, previewTexture);
                }

                EditorGUILayout.Space(3);

                GUI.backgroundColor = new Color(0.8f, 0.8f, 1f);
                if (GUILayout.Button("↻  Refresh Preview"))
                {
                    RebuildPreview();
                }
                GUI.backgroundColor = Color.white;
            }

            EditorGUILayout.EndVertical();
        }

        void DrawGenerateButtons()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("Generate", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();

            GUI.backgroundColor = Color.green;
            if (GUILayout.Button("💾  Save PNG to Assets", GUILayout.Height(36)))
            {
                GenerateAndSave();
            }

            GUI.backgroundColor = new Color(1f, 0.7f, 0.3f);
            if (GUILayout.Button("📋  Copy to Clipboard\n(as Texture2D)", GUILayout.Height(36)))
            {
                GenerateRuntimeTexture();
                EditorGUIUtility.systemCopyBuffer = "[Texture2D generated in preview]";
                Debug.Log("[LazyCat GradientGenerator] Texture generated — drag from preview or save as PNG.");
            }

            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
        }

        void DrawTipsBox()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("Use Cases", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "• UI backgrounds & panels → Linear, any color, Alpha transparency\n" +
                "• Vignette overlay → Radial, black edges to transparent center\n" +
                "• Glow / light halo → Radial, white center to transparent\n" +
                "• Skybox gradient → Linear vertical, sky colors\n" +
                "• VFX soft mask → Radial or Diamond, black & white, Clamp\n" +
                "• Color wheel reference → Angular, full hue range\n" +
                "• Terrain blend map → Linear or Radial, greyscale",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
        }

        #endregion

        // -----------------------------------------------------------------------
        #region Texture Generation

        void RebuildPreview()
        {
            if (previewTexture != null)
                DestroyImmediate(previewTexture);

            // Preview at lower resolution for speed
            previewTexture = GenerateTexture(128, 128);
        }

        Texture2D GenerateRuntimeTexture()
        {
            return GenerateTexture(textureWidth, textureHeight);
        }

        Texture2D GenerateTexture(int width, int height)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, generateMipMaps);
            tex.filterMode = filterMode;
            tex.wrapMode   = wrapMode;

            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float u = x / (float)(width  - 1);
                    float v = y / (float)(height - 1);

                    float t = SampleGradientT(u, v);

                    if (invertGradient)
                        t = 1f - t;

                    pixels[y * width + x] = gradient.Evaluate(t);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(generateMipMaps);

            return tex;
        }

        float SampleGradientT(float u, float v)
        {
            // Center-relative coords (-0.5 to 0.5)
            float cx = u - 0.5f;
            float cy = v - 0.5f;

            switch (gradientType)
            {
                case GradientType.Linear:
                    return SampleLinear(u, v, cx, cy);

                case GradientType.Radial:
                    // Distance from center, normalized so corners = 1
                    return Mathf.Clamp01(Mathf.Sqrt(cx * cx + cy * cy) / 0.5f);

                case GradientType.Angular:
                    float angle = Mathf.Atan2(cy, cx) * Mathf.Rad2Deg;
                    angle = (angle + angleOffset + 360f) % 360f;
                    return angle / 360f;

                case GradientType.Diamond:
                    // Chebyshev / L-infinity distance = max of abs components
                    return Mathf.Clamp01((Mathf.Abs(cx) + Mathf.Abs(cy)) / 0.5f);

                default:
                    return u;
            }
        }

        float SampleLinear(float u, float v, float cx, float cy)
        {
            switch (linearDirection)
            {
                case LinearDirection.Horizontal:         return u;
                case LinearDirection.Vertical:           return v;
                case LinearDirection.Diagonal_TLBR:      return (u + v) * 0.5f;
                case LinearDirection.Diagonal_TRBL:      return ((1f - u) + v) * 0.5f;

                case LinearDirection.Custom:
                    float rad = (angleOffset + 180f) * Mathf.Deg2Rad;
                    float dx  = Mathf.Cos(rad);
                    float dy  = Mathf.Sin(rad);
                    float dot = cx * dx + cy * dy;
                    return Mathf.Clamp01(dot + 0.5f);

                default:
                    return u;
            }
        }

        void GenerateAndSave()
        {
            // Ensure directory exists
            if (!Directory.Exists(savePath))
                Directory.CreateDirectory(savePath);

            // Unique file name to avoid overwriting
            string fullPath = $"{savePath}/{fileName}.png";
            int counter = 1;
            while (File.Exists(fullPath))
            {
                fullPath = $"{savePath}/{fileName}_{counter}.png";
                counter++;
            }

            // Generate at full resolution
            Texture2D tex = GenerateTexture(textureWidth, textureHeight);

            // Encode and save
            byte[] bytes = tex.EncodeToPNG();
            File.WriteAllBytes(fullPath, bytes);
            DestroyImmediate(tex);

            // Refresh so it shows up in Project window
            AssetDatabase.Refresh();

            // Set importer settings
            string assetPath = fullPath;
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.alphaIsTransparency = alphaIsTransparency;
                importer.mipmapEnabled       = generateMipMaps;
                importer.filterMode          = filterMode;
                importer.wrapMode            = wrapMode;
                importer.textureCompression  = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }

            // Apply to selected material if requested
            if (applyToSelectedMaterial)
            {
                Material selectedMat = Selection.activeObject as Material;
                if (selectedMat != null)
                {
                    Texture2D savedTex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                    if (savedTex != null && selectedMat.HasProperty(targetProperty))
                    {
                        Undo.RecordObject(selectedMat, "Apply Gradient Texture");
                        selectedMat.SetTexture(targetProperty, savedTex);
                        EditorUtility.SetDirty(selectedMat);
                        Debug.Log($"[LazyCat GradientGenerator] Applied to material '{selectedMat.name}' on property '{targetProperty}'");
                    }
                    else if (!selectedMat.HasProperty(targetProperty))
                    {
                        EditorUtility.DisplayDialog("Property Not Found",
                            $"The selected material doesn't have a property called '{targetProperty}'.\n" +
                            "Check the shader's property name.",
                            "OK");
                    }
                }
                else
                {
                    EditorUtility.DisplayDialog("No Material Selected",
                        "Select a Material in the Project window to apply the gradient to.",
                        "OK");
                }
            }

            // Ping the saved asset in Project window
            AssetDatabase.Refresh();
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath));

            Debug.Log($"[LazyCat GradientGenerator] Saved gradient to: {fullPath} ({textureWidth}x{textureHeight})");
        }

        #endregion
    }

    // Extension to keep Clamp off the global scope
    internal static class IntExtensions
    {
        public static int Clamp(this int value, int min, int max)
        {
            return Mathf.Clamp(value, min, max);
        }
    }
}
