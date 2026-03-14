#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using UnityEngine.UI;
using TMPro;

namespace LazyCat.PerformanceSystem
{

/// <summary>
/// Open via:  Tools → Lazy Cat → Perf Monitor Settings
///
/// NOTE: Must live inside an Editor folder, e.g.:
///   Assets/LazyCat/PerformanceSystem/Editor/PerformanceMonitorSettingsWindow.cs
///
/// Architecture — each panel is a SINGLE GO that is both the background and the layout root:
///   • Image on the panel GO itself  →  bg auto-sizes with its children. No separate Bg GO.
///   • VerticalLayoutGroup + ContentSizeFitter  →  height hugs rows automatically
///   • Each row has HorizontalLayoutGroup with flex widths  →  fills panel width perfectly
///
/// Result:
///   • Toggle a stat row on/off at runtime  →  panel bg instantly resizes. Zero code needed.
///   • Change panel width / font size / padding in Setup + Regenerate  →  everything reflows.
///   • Zero per-frame layout cost — Unity's layout only recalculates when a child is dirtied.
/// </summary>
public class PerformanceMonitorSettingsWindow : EditorWindow
{
    private int _tab;
    private static readonly string[] TAB_NAMES = { "Setup", "Settings" };
    private Vector2 _setupScroll;
    private Vector2 _settingsScroll;

    // ── Setup ─────────────────────────────────────────────────────────────
    private PerformanceMonitor _monitor;
    private Canvas             _targetCanvas;
    private TMP_FontAsset      _font;

    private Color _bgColor        = new Color(0.06f, 0.06f, 0.06f, 0.88f);
    private Color _labelColor     = new Color(0.72f, 0.72f, 0.72f, 1f);
    private Color _valueColor     = new Color(1f,    1f,    1f,    1f);
    private Color _headerColor    = new Color(0.39f, 0.86f, 0.39f, 1f);

    private float _fontSize        = 13f;
    private float _headerFontSize  = 14f;
    private float _panelWidth      = 240f;
    private float _rowHeight       = 20f;
    private float _padding         = 8f;
    private float _cornerOffset    = 12f;
    private int   _graphWidth      = 256;
    private int   _graphHeight     = 60;

    // ── Settings ──────────────────────────────────────────────────────────
    private bool  _useAveraging   = true;
    private int   _avgSampleCount = 60;
    private float _updateInterval = 0.1f;

    private bool _enableStats   = true;
    private bool _enableNetwork = true;
    private bool _enableGraphs  = true;
    private bool _enableSystem  = true;

    private bool _showFps       = true;
    private bool _showFrameTime = true;
    private bool _showCpu       = true;
    private bool _showGpu       = true;
    private bool _showRam       = true;
    private bool _showGpuMem    = true;
    private bool _showDrawCalls = true;
    private bool _showTriangles = true;
    private bool _showVertices  = false;
    private bool _showSetPass   = true;
    private bool _showGcAlloc   = true;
    private bool _showBatches   = false;

    private float _fpsBad        = 30f;
    private float _fpsGood       = 60f;
    private int   _pingBad       = 150;
    private int   _pingOk        = 80;
    private float _packetLossBad = 10f;
    private float _packetLossOk  = 2f;

    private bool  _settingsLoaded;
    private const string PP = "LazyCat.PerfMon.";

    // ── Menu ──────────────────────────────────────────────────────────────
    [MenuItem("Tools/Lazy Cat/Perf Monitor Settings")]
    public static void Open()
    {
        var w = GetWindow<PerformanceMonitorSettingsWindow>(false, "Perf Monitor");
        w.titleContent = new GUIContent("Perf Monitor",
            EditorGUIUtility.IconContent("d_Profiler.CPU").image);
        w.minSize = new Vector2(360f, 520f);
        w.Show();
    }

    private void OnEnable()
    {
        LoadPrefs();
        if (_monitor      == null) _monitor      = FindFirstObjectByType<PerformanceMonitor>();
        if (_targetCanvas == null) _targetCanvas = FindFirstObjectByType<Canvas>();
    }

    private void OnDisable() => SavePrefs();

    private void OnGUI()
    {
        DrawToolbar();
        float bodyY = EditorStyles.toolbar.fixedHeight;
        var   bodyR = new Rect(0, bodyY, position.width, position.height - bodyY);
        if (_tab == 0) DrawSetupTab(bodyR);
        else           DrawSettingsTab(bodyR);
        if (Event.current.type == EventType.MouseMove) Repaint();
    }

    private void DrawToolbar()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        for (int i = 0; i < TAB_NAMES.Length; i++)
        {
            bool sel = _tab == i;
            if (GUILayout.Toggle(sel, TAB_NAMES[i], EditorStyles.toolbarButton,
                GUILayout.Width(72)) && !sel) _tab = i;
        }
        GUILayout.FlexibleSpace();
        EditorGUILayout.EndHorizontal();
    }

    // ─────────────────────────────────────────────────────────────────────
    // SETUP TAB
    // ─────────────────────────────────────────────────────────────────────
    private void DrawSetupTab(Rect r)
    {
        float pad = 12f, fw = r.width - pad * 2f;
        GUI.BeginGroup(r);
        _setupScroll = GUI.BeginScrollView(new Rect(0,0,r.width,r.height), _setupScroll,
            new Rect(0,0,r.width-14,1040f));
        float y = 8f;

        y = SH(y, pad, fw, "Target");
        MiniLabel(new Rect(pad,y,fw,16), "Monitor Component");
        _monitor = (PerformanceMonitor)EditorGUI.ObjectField(new Rect(pad,y+16,fw,18), _monitor, typeof(PerformanceMonitor), true); y+=38;
        MiniLabel(new Rect(pad,y,fw,16), "Target Canvas");
        _targetCanvas = (Canvas)EditorGUI.ObjectField(new Rect(pad,y+16,fw,18), _targetCanvas, typeof(Canvas), true); y+=38;
        if (_monitor      == null) { EditorGUI.HelpBox(new Rect(pad,y,fw,32), "No Monitor — Generate creates one automatically.", MessageType.Info);    y+=38; }
        if (_targetCanvas == null) { EditorGUI.HelpBox(new Rect(pad,y,fw,32), "Assign a Canvas to build the UI inside.",           MessageType.Warning); y+=38; }
        y+=4;

        y = SH(y, pad, fw, "Font");
        MiniLabel(new Rect(pad,y,fw,16), "TMP Font Asset");
        _font = (TMP_FontAsset)EditorGUI.ObjectField(new Rect(pad,y+16,fw,18), _font, typeof(TMP_FontAsset), false); y+=38;
        if (_font == null) { EditorGUI.HelpBox(new Rect(pad,y,fw,26), "No font — TMP default will be used.", MessageType.None); y+=30; }
        y+=4;

        y = SH(y, pad, fw, "Colors");
        _bgColor     = CRow(y,pad,fw,"Panel Background",_bgColor);     y+=22;
        _labelColor  = CRow(y,pad,fw,"Label Text",      _labelColor);  y+=22;
        _valueColor  = CRow(y,pad,fw,"Value Text",      _valueColor);  y+=22;
        _headerColor = CRow(y,pad,fw,"Header / Active", _headerColor); y+=22;
        y+=4;
        DrawColorPreview(new Rect(pad,y,fw,44)); y+=50;

        y = SH(y, pad, fw, "Layout");
        _panelWidth     = SRow(y,pad,fw,"Panel Width",      _panelWidth,    120f,420f); y+=36;
        _rowHeight      = SRow(y,pad,fw,"Row Height",       _rowHeight,     14f, 32f);  y+=36;
        _fontSize       = SRow(y,pad,fw,"Font Size",        _fontSize,      8f,  22f);  y+=36;
        _headerFontSize = SRow(y,pad,fw,"Header Font Size", _headerFontSize,8f,  24f);  y+=36;
        _padding        = SRow(y,pad,fw,"Padding",          _padding,       2f,  20f);  y+=36;
        _cornerOffset   = SRow(y,pad,fw,"Corner Offset",    _cornerOffset,  4f,  40f);  y+=36;
        y+=4;

        y = SH(y, pad, fw, "Graph Size");
        MiniLabel(new Rect(pad,y,fw,16), "Width (per graph)");
        _graphWidth  = EditorGUI.IntSlider(new Rect(pad,y+16,fw,18),_graphWidth, 64,512); y+=38;
        MiniLabel(new Rect(pad,y,fw,16), "Height (per graph)");
        _graphHeight = EditorGUI.IntSlider(new Rect(pad,y+16,fw,18),_graphHeight,24,160); y+=38;
        y+=4;

        bool canGen = _targetCanvas != null;
        EditorGUI.BeginDisabledGroup(!canGen);
        var ob = GUI.backgroundColor;
        GUI.backgroundColor = canGen ? new Color(0.35f,0.75f,0.35f) : Color.grey;
        if (GUI.Button(new Rect(pad,y,fw,34),"Generate UI  +  Wire References",
            new GUIStyle(GUI.skin.button){fontSize=13,fontStyle=FontStyle.Bold})) Generate();
        GUI.backgroundColor = ob;
        EditorGUI.EndDisabledGroup();

        GUI.EndScrollView(); GUI.EndGroup();
    }

    // ─────────────────────────────────────────────────────────────────────
    // SETTINGS TAB
    // ─────────────────────────────────────────────────────────────────────
    private void DrawSettingsTab(Rect r)
    {
        float pad = 12f, fw = r.width - pad * 2f;
        GUI.BeginGroup(r);
        _settingsScroll = GUI.BeginScrollView(new Rect(0,0,r.width,r.height), _settingsScroll,
            new Rect(0,0,r.width-14,1080f));
        float y = 8f;

        y = SH(y, pad, fw, "Panel Visibility");
        EditorGUI.HelpBox(new Rect(pad,y,fw,24),"Remove entire panels from the toggle cycle.",MessageType.None); y+=28;
        y = BRow(y,pad,fw,"Stats",   ref _enableStats);
        y = BRow(y,pad,fw,"Network", ref _enableNetwork);
        y = BRow(y,pad,fw,"Graphs",  ref _enableGraphs);
        y = BRow(y,pad,fw,"System",  ref _enableSystem);
        y+=4;

        y = SH(y, pad, fw, "Stats — Visible Rows");
        EditorGUI.HelpBox(new Rect(pad,y,fw,24),"Toggle individual stat rows on/off.",MessageType.None); y+=28;
        float c2 = pad + fw*0.5f;
        bool[] sv = {_showFps,_showFrameTime,_showCpu,_showGpu,_showRam,_showGpuMem,
                      _showDrawCalls,_showTriangles,_showVertices,_showSetPass,_showGcAlloc,_showBatches};
        string[] sl = {"FPS","Frame Time","CPU ms","GPU ms","RAM","GPU Mem",
                        "Draw Calls","Triangles","Vertices","Set Pass","GC Alloc","Batches"};
        for (int i = 0; i < sl.Length; i += 2)
        {
            sv[i] = EditorGUI.Toggle(new Rect(pad,y+1,16,16),sv[i]);
            EditorGUI.LabelField(new Rect(pad+20,y,fw*0.44f,18),sl[i],EditorStyles.label);
            if (i+1 < sl.Length)
            {
                sv[i+1] = EditorGUI.Toggle(new Rect(c2,y+1,16,16),sv[i+1]);
                EditorGUI.LabelField(new Rect(c2+20,y,fw*0.44f,18),sl[i+1],EditorStyles.label);
            }
            y+=22;
        }
        _showFps=sv[0];_showFrameTime=sv[1];_showCpu=sv[2];_showGpu=sv[3];
        _showRam=sv[4];_showGpuMem=sv[5];_showDrawCalls=sv[6];_showTriangles=sv[7];
        _showVertices=sv[8];_showSetPass=sv[9];_showGcAlloc=sv[10];_showBatches=sv[11];
        y+=4;

        y = SH(y, pad, fw, "Update Rate");
        MiniLabel(new Rect(pad,y,fw,16), $"Interval: {_updateInterval:F2}s = {1f/_updateInterval:F0}/sec");
        _updateInterval = EditorGUI.Slider(new Rect(pad,y+16,fw,18),_updateInterval,0.05f,1f); y+=38; y+=4;

        y = SH(y, pad, fw, "Averaging");
        y = BRow(y,pad,fw,"Average FPS (smooths noise)",ref _useAveraging);
        if (_useAveraging)
        {
            MiniLabel(new Rect(pad+16,y,fw,16),"Sample count: "+_avgSampleCount);
            _avgSampleCount = EditorGUI.IntSlider(new Rect(pad+16,y+16,fw-16,18),_avgSampleCount,4,120); y+=38;
            EditorGUI.HelpBox(new Rect(pad+16,y,fw-16,26),"Higher = smoother, slower spike response.",MessageType.None); y+=30;
        }
        y+=4;

        y = SH(y, pad, fw, "FPS Thresholds");
        MiniLabel(new Rect(pad,y,fw,16),$"Good ≥ {_fpsGood:F0} fps   Bad < {_fpsBad:F0} fps"); y+=18;
        _fpsGood = EditorGUI.Slider(new Rect(pad,y,fw,18),_fpsGood,30f,144f); y+=24;
        _fpsBad  = EditorGUI.Slider(new Rect(pad,y,fw,18),_fpsBad, 5f, 60f);  y+=24;
        DrawThresholdBar(new Rect(pad,y,fw,14),_fpsBad,_fpsGood,144f,"fps"); y+=22; y+=4;

        y = SH(y, pad, fw, "Network Thresholds");
        MiniLabel(new Rect(pad,y,fw,16),$"Ping  good < {_pingOk} ms   bad > {_pingBad} ms"); y+=18;
        _pingOk  = EditorGUI.IntField(new Rect(pad,         y,fw*0.44f,18),_pingOk);
        _pingBad = EditorGUI.IntField(new Rect(pad+fw*0.5f, y,fw*0.44f,18),_pingBad); y+=24;
        DrawThresholdBar(new Rect(pad,y,fw,14),_pingOk,_pingBad,300f,"ms"); y+=22;
        MiniLabel(new Rect(pad,y,fw,16),$"Packet Loss  good < {_packetLossOk:F1}%   bad > {_packetLossBad:F1}%"); y+=18;
        _packetLossOk  = EditorGUI.Slider(new Rect(pad,         y,fw*0.44f,18),_packetLossOk, 0f,10f);
        _packetLossBad = EditorGUI.Slider(new Rect(pad+fw*0.5f, y,fw*0.44f,18),_packetLossBad,1f,50f); y+=24;
        DrawThresholdBar(new Rect(pad,y,fw,14),_packetLossOk,_packetLossBad,50f,"%"); y+=22; y+=4;

        y = SH(y, pad, fw, "Apply");
        bool hasMon = _monitor != null;
        EditorGUI.BeginDisabledGroup(!hasMon);
        var ob2 = GUI.backgroundColor;
        GUI.backgroundColor = hasMon ? new Color(0.35f,0.65f,0.95f) : Color.grey;
        if (GUI.Button(new Rect(pad,y,fw*0.6f,28),"Apply to Monitor",
            new GUIStyle(GUI.skin.button){fontStyle=FontStyle.Bold})) ApplySettingsToMonitor();
        GUI.backgroundColor = ob2;
        EditorGUI.EndDisabledGroup();
        if (GUI.Button(new Rect(pad+fw*0.65f,y,fw*0.33f,28),"Reset Defaults")) ResetSettingsToDefaults();
        y+=34;
        EditorGUI.HelpBox(new Rect(pad,y,fw,28),
            hasMon?"Saved to EditorPrefs. Applied automatically on Generate.":
                    "Assign a Monitor in Setup tab to apply at runtime.",
            hasMon?MessageType.None:MessageType.Warning);

        GUI.EndScrollView(); GUI.EndGroup();
    }

    // ─────────────────────────────────────────────────────────────────────
    // GENERATE
    // ─────────────────────────────────────────────────────────────────────
    private void Generate()
    {
        Undo.SetCurrentGroupName("Generate Performance Monitor UI");
        int grp = Undo.GetCurrentGroup();

        if (_monitor == null)
        {
            var mg = new GameObject("PerformanceMonitor");
            Undo.RegisterCreatedObjectUndo(mg, "Create PerformanceMonitor");
            _monitor = mg.AddComponent<PerformanceMonitor>();
        }

        var existing = _targetCanvas.transform.Find("PerformanceMonitor_Root");
        if (existing != null) Undo.DestroyObjectImmediate(existing.gameObject);

        // Root — top-left anchor, pivot top-left.
        // A VerticalLayoutGroup stacks panels on top of each other (only one visible at a time
        // but the root still needs to know its bounds for the CSF).
        // ContentSizeFitter (both PreferredSize) makes the root hug whichever panel is active.
        // LayoutElement.minWidth enforces _panelWidth as the floor — system panel can grow wider.
        var root   = NewGO("PerformanceMonitor_Root", _targetCanvas.transform);
        var rootRt = RT(root);
        rootRt.anchorMin        = new Vector2(0, 1);
        rootRt.anchorMax        = new Vector2(0, 1);
        rootRt.pivot            = new Vector2(0, 1);
        rootRt.anchoredPosition = new Vector2(_cornerOffset, -_cornerOffset);
        rootRt.sizeDelta        = new Vector2(_panelWidth, 0);

        // VLG on root stacks child panels (panels SetActive themselves, VLG reflows)
        var rootVlg = root.AddComponent<VerticalLayoutGroup>();
        rootVlg.padding                = new RectOffset(0,0,0,0);
        rootVlg.spacing                = 0f;
        rootVlg.childAlignment         = TextAnchor.UpperLeft;
        rootVlg.childControlWidth      = true;
        rootVlg.childControlHeight     = true;
        rootVlg.childForceExpandWidth  = true;   // panels fill root width
        rootVlg.childForceExpandHeight = false;

        // CSF both axes: height = active panel height, width = max(minWidth, panel preferredWidth)
        var rootCsf = root.AddComponent<ContentSizeFitter>();
        rootCsf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        rootCsf.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;

        // LayoutElement: minWidth is the floor. System panel may report wider preferred width.
        var rootLE = root.AddComponent<LayoutElement>();
        rootLE.minWidth = _panelWidth;

        var (statsGo,  statsVals)  = BuildStatsPanel(root.transform);
        var (netGo,    netVals)    = BuildNetworkPanel(root.transform);
        var (graphsGo, graphRefs)  = BuildGraphsPanel(root.transform);
        var (systemGo, sysVals)    = BuildSystemPanel(root.transform);

        var so = new SerializedObject(_monitor);

        // Panel + bg are the SAME GO now — no separate Bg GO needed
        so.FindProperty("statsPanel")  .objectReferenceValue = statsGo;
        so.FindProperty("statsBg")     .objectReferenceValue = statsGo;
        so.FindProperty("networkPanel").objectReferenceValue = netGo;
        so.FindProperty("networkBg")   .objectReferenceValue = netGo;
        so.FindProperty("graphsPanel") .objectReferenceValue = graphsGo;
        so.FindProperty("graphsBg")    .objectReferenceValue = graphsGo;
        so.FindProperty("systemPanel") .objectReferenceValue = systemGo;
        so.FindProperty("systemBg")    .objectReferenceValue = systemGo;

        string[] statP = {"fpsValue","frameTimeValue","cpuValue","gpuValue","ramValue",
                           "gpuMemValue","drawCallsValue","trianglesValue","verticesValue",
                           "setPassValue","gcAllocValue","batchesValue"};
        for (int i = 0; i < statP.Length; i++)
            so.FindProperty(statP[i]).objectReferenceValue = statsVals[i];

        // Row GO = value TMP's direct parent (Row_X → HLG)
        string[] rowP = {"rowFps","rowFrameTime","rowCpu","rowGpu","rowRam","rowGpuMem",
                          "rowDrawCalls","rowTriangles","rowVertices","rowSetPass","rowGcAlloc","rowBatches"};
        for (int i = 0; i < rowP.Length; i++)
            so.FindProperty(rowP[i]).objectReferenceValue = statsVals[i]?.transform.parent.gameObject;

        string[] netP = {"netRoleValue","netPingValue","netPacketLossValue","netBytesInValue",
                          "netBytesOutValue","netPacketsInValue","netPacketsOutValue",
                          "netPlayersValue","netSessionValue","netCustomValue"};
        for (int i = 0; i < netP.Length; i++)
            so.FindProperty(netP[i]).objectReferenceValue = netVals[i];

        so.FindProperty("fpsGraphImage")  .objectReferenceValue = graphRefs[0];
        so.FindProperty("frameGraphImage").objectReferenceValue = graphRefs[1];
        so.FindProperty("ramGraphImage")  .objectReferenceValue = graphRefs[2];
        so.FindProperty("fpsGraphLabel")  .objectReferenceValue = graphRefs[3];
        so.FindProperty("frameGraphLabel").objectReferenceValue = graphRefs[4];
        so.FindProperty("ramGraphLabel")  .objectReferenceValue = graphRefs[5];

        string[] sysP = {"sysDeviceValue","sysGpuValue","sysOsValue","sysCpuValue",
                          "sysRamValue","sysResValue","sysApiValue","sysBuildValue","sysUnityValue"};
        for (int i = 0; i < sysP.Length; i++)
            so.FindProperty(sysP[i]).objectReferenceValue = sysVals[i];

        so.FindProperty("monitorRoot")   .objectReferenceValue = rootRt;
        so.FindProperty("graphWidth")    .intValue   = _graphWidth;
        so.FindProperty("graphHeight")   .intValue   = _graphHeight;
        so.FindProperty("updateInterval").floatValue = _updateInterval;
        so.ApplyModifiedProperties();

        ApplySettingsToMonitor();
        Undo.CollapseUndoOperations(grp);
        EditorUtility.SetDirty(_monitor);
        Selection.activeGameObject = root;

        Debug.Log("[PerfMon] UI generated and all references wired.");
        EditorUtility.DisplayDialog("Done","Performance Monitor UI generated!\nAll references wired.","OK");
    }

    // ─────────────────────────────────────────────────────────────────────
    // APPLY SETTINGS
    // ─────────────────────────────────────────────────────────────────────
    private void ApplySettingsToMonitor()
    {
        if (_monitor == null) return;
        var so = new SerializedObject(_monitor);
        so.FindProperty("updateInterval").floatValue = _updateInterval;
        so.ApplyModifiedProperties();
        _monitor.SetAveraging(_useAveraging, _avgSampleCount);
        _monitor.SetFpsThresholds(_fpsBad, _fpsGood);
        _monitor.SetPingThresholds(_pingOk, _pingBad);
        _monitor.SetPacketLossThresholds(_packetLossOk, _packetLossBad);
        _monitor.SetPanelVisibility(_enableStats, _enableNetwork, _enableGraphs, _enableSystem);
        _monitor.SetStatVisibility(_showFps,_showFrameTime,_showCpu,_showGpu,_showRam,_showGpuMem,
            _showDrawCalls,_showTriangles,_showVertices,_showSetPass,_showGcAlloc,_showBatches);
        EditorUtility.SetDirty(_monitor);
        SavePrefs();
    }

    // ─────────────────────────────────────────────────────────────────────
    // PANEL BUILDERS  — Layout-group driven
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Panel GO = background Image + VerticalLayoutGroup + ContentSizeFitter.
    /// Width comes from the root RT. Height auto-fits children. No separate bg GO.
    /// </summary>
    private GameObject MakePanel(string name, Transform parent)
    {
        var go = NewGO(name + "Panel", parent);
        // RT anchors don't matter — the root VLG drives position and width.
        // Just zero everything out; VLG + CSF on both the panel and root do the rest.
        var rt = RT(go);
        rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
        rt.pivot     = new Vector2(0, 1);
        rt.sizeDelta = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;

        // Background on this GO — resizes automatically with the VLG below
        var img = go.AddComponent<Image>();
        img.color         = _bgColor;
        img.raycastTarget = false;
        var spr = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");
        if (spr != null) { img.sprite = spr; img.type = Image.Type.Sliced; }

        // Panel-level VLG stacks its own rows
        var vlg = go.AddComponent<VerticalLayoutGroup>();
        vlg.padding                = new RectOffset((int)_padding,(int)_padding,(int)_padding,(int)_padding);
        vlg.spacing                = 2f;
        vlg.childAlignment         = TextAnchor.UpperLeft;
        vlg.childControlWidth      = true;
        vlg.childControlHeight     = true;
        vlg.childForceExpandWidth  = true;   // rows fill panel width (root drives that width)
        vlg.childForceExpandHeight = false;

        // Panel CSF: height = preferred (fits rows). Width = unconstrained (root VLG sets it).
        var csf = go.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        csf.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;

        // LayoutElement lets the root VLG know this panel exists in the layout flow
        var le = go.AddComponent<LayoutElement>();
        le.flexibleWidth = 1f;

        go.SetActive(false);
        return go;
    }

    /// <summary>Header row — bold title, fixed height via LayoutElement.</summary>
    private void MakeHeader(Transform parent, string title)
    {
        float h  = _headerFontSize + 8f;
        var   go = NewGO("Header", parent);
        RT(go).sizeDelta = new Vector2(0, h);

        var le = go.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = h;
        // flexibleWidth=1 works in normal panels (forceExpandWidth=true).
        // In the system panel (forceExpandWidth=false) TMP reports its own preferredWidth.
        le.flexibleWidth = 1f;
        le.minWidth = 60f;

        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text               = title;
        tmp.color              = _headerColor;
        tmp.fontSize           = _headerFontSize;
        tmp.fontStyle          = FontStyles.Bold;
        tmp.alignment          = TextAlignmentOptions.MidlineLeft;
        tmp.enableWordWrapping = false;
        tmp.raycastTarget      = false;
        if (_font != null) tmp.font = _font;
    }

    /// <summary>
    /// Data row: label | value via HorizontalLayoutGroup + flex widths.
    /// labelFlex / valueFlex control relative widths (not pixels — fully responsive).
    /// </summary>
    private TMP_Text MakeRow(Transform parent, string label, string id,
                             float labelFlex = 1f, float valueFlex = 1.2f,
                             bool valueWrap = false)
    {
        float h = valueWrap ? _rowHeight * 2f : _rowHeight;

        var rowGo = NewGO("Row_" + id, parent);
        RT(rowGo).sizeDelta = new Vector2(0, h);

        var le = rowGo.AddComponent<LayoutElement>();
        le.minHeight = le.preferredHeight = h;
        le.flexibleWidth = 1f;

        var hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
        hlg.padding                = new RectOffset(0,0,0,0);
        hlg.spacing                = 4f;
        hlg.childAlignment         = TextAnchor.MiddleLeft;
        hlg.childControlWidth      = true;
        hlg.childControlHeight     = true;
        hlg.childForceExpandWidth  = false;
        hlg.childForceExpandHeight = true;

        // Label
        var lGo = NewGO("Label_"+id, rowGo.transform);
        RT(lGo);
        var lLE = lGo.AddComponent<LayoutElement>();
        lLE.flexibleWidth = labelFlex; lLE.minWidth = 36f;
        var lt = lGo.AddComponent<TextMeshProUGUI>();
        lt.text = label+":"; lt.color = _labelColor; lt.fontSize = _fontSize;
        lt.alignment = TextAlignmentOptions.MidlineLeft;
        lt.enableWordWrapping = false;
        lt.overflowMode = TextOverflowModes.Ellipsis;
        lt.raycastTarget = false;
        if (_font != null) lt.font = _font;

        // Value
        var vGo = NewGO("Value_"+id, rowGo.transform);
        RT(vGo);
        var vLE = vGo.AddComponent<LayoutElement>();
        vLE.flexibleWidth = valueFlex; vLE.minWidth = 28f;
        var vt = vGo.AddComponent<TextMeshProUGUI>();
        vt.text = "--"; vt.color = _valueColor; vt.fontSize = _fontSize;
        vt.alignment = valueWrap ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.MidlineRight;
        vt.enableWordWrapping = valueWrap;
        vt.overflowMode = valueWrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
        vt.raycastTarget = false;
        if (_font != null) vt.font = _font;

        return vt;
    }

    // ── Concrete panel builders ───────────────────────────────────────────

    private (GameObject, TMP_Text[]) BuildStatsPanel(Transform parent)
    {
        var go = MakePanel("Stats", parent);
        MakeHeader(go.transform, "PERFORMANCE");
        return (go, new TMP_Text[]
        {
            MakeRow(go.transform,"FPS",       "FPS"),
            MakeRow(go.transform,"Frame",     "Frame"),
            MakeRow(go.transform,"CPU",       "CPU"),
            MakeRow(go.transform,"GPU",       "GPU"),
            MakeRow(go.transform,"RAM",       "RAM"),
            MakeRow(go.transform,"GPU Mem",   "GpuMem"),
            MakeRow(go.transform,"Draw Calls","DrawCalls"),
            MakeRow(go.transform,"Triangles", "Triangles"),
            MakeRow(go.transform,"Vertices",  "Vertices"),
            MakeRow(go.transform,"Set Pass",  "SetPass"),
            MakeRow(go.transform,"GC Alloc",  "GcAlloc"),
            MakeRow(go.transform,"Batches",   "Batches"),
        });
    }

    private (GameObject, TMP_Text[]) BuildNetworkPanel(Transform parent)
    {
        var go = MakePanel("Network", parent);
        MakeHeader(go.transform, "NETWORK");
        return (go, new TMP_Text[]
        {
            MakeRow(go.transform,"Role",       "Role"),
            MakeRow(go.transform,"Ping",       "Ping"),
            MakeRow(go.transform,"Packet Loss","PacketLoss"),
            MakeRow(go.transform,"Bytes In",   "BytesIn"),
            MakeRow(go.transform,"Bytes Out",  "BytesOut"),
            MakeRow(go.transform,"Pkts In",    "PktsIn"),
            MakeRow(go.transform,"Pkts Out",   "PktsOut"),
            MakeRow(go.transform,"Players",    "Players"),
            MakeRow(go.transform,"Session",    "Session"),
            MakeRow(go.transform,"Custom",     "Custom"),
        });
    }

    private (GameObject, TMP_Text[]) BuildSystemPanel(Transform parent)
    {
        // System panel uses its own MakePanel variant:
        //   • childForceExpandWidth = false  → children report their natural preferredWidth
        //   • CSF horizontal = PreferredSize  → panel width = widest child
        //   • Root CSF (PreferredSize) then picks this up and widens the root
        //   • LayoutElement.minWidth on root enforces the floor so other panels stay wide enough
        //   This means the panel auto-widens to fit the longest device/GPU name,
        //   fires only when SetActive(true) — zero per-frame cost.
        var go = NewGO("SystemPanel", parent);
        var rt = RT(go);
        rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
        rt.pivot     = new Vector2(0, 1);
        rt.sizeDelta = Vector2.zero;
        rt.anchoredPosition = Vector2.zero;

        var img = go.AddComponent<Image>();
        img.color = _bgColor; img.raycastTarget = false;
        var spr = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");
        if (spr != null) { img.sprite = spr; img.type = Image.Type.Sliced; }

        // System panel VLG: childForceExpandWidth=false so rows report natural preferred width
        // which bubbles up through the panel CSF → root CSF to widen the whole stack.
        var vlg = go.AddComponent<VerticalLayoutGroup>();
        vlg.padding                = new RectOffset((int)_padding,(int)_padding,(int)_padding,(int)_padding);
        vlg.spacing                = 2f;
        vlg.childAlignment         = TextAnchor.UpperLeft;
        vlg.childControlWidth      = true;
        vlg.childControlHeight     = true;
        vlg.childForceExpandWidth  = false;  // KEY: natural width bubbles up
        vlg.childForceExpandHeight = false;

        // Both PreferredSize: height fits rows, width fits widest row
        var csf = go.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        csf.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;

        // LayoutElement with flexibleWidth=1 so root VLG includes it in layout flow
        var panelLE = go.AddComponent<LayoutElement>();
        panelLE.flexibleWidth = 1f;

        go.SetActive(false);

        MakeHeader(go.transform, "SYSTEM");

        // System rows: single-line, no wrapping, no flex — just label + value side by side.
        // TMP measures the actual text width so the panel knows how wide to be.
        // maxWidth caps absurdly long strings (e.g. full OS build number).
        return (go, new TMP_Text[]
        {
            MakeSysRow(go.transform,"Device", "Device"),
            MakeSysRow(go.transform,"GPU",    "Gpu"),
            MakeSysRow(go.transform,"OS",     "Os"),
            MakeSysRow(go.transform,"CPU",    "Cpu"),
            MakeSysRow(go.transform,"Sys RAM","Ram"),
            MakeSysRow(go.transform,"Screen", "Res"),
            MakeSysRow(go.transform,"API",    "Api"),
            MakeSysRow(go.transform,"Build",  "Build"),
            MakeSysRow(go.transform,"Unity",  "Unity"),
        });
    }

    /// <summary>
    /// System-panel row — single line, no word wrap, no flex.
    /// Uses LayoutElement.preferredWidth = 0 and lets TMP report its natural width.
    /// The VLG (childForceExpandWidth=false) respects this, which propagates up to
    /// the panel CSF and then the root CSF to auto-size the whole stack.
    /// A SysRowResizer component clamps the width to maxWidth after the first layout pass.
    /// </summary>
    /// <summary>
    /// System panel row — single-line, no word-wrap, no flex expansion.
    /// Label is fixed-width (preferredWidth = measured label text).
    /// Value has no preferredWidth override — TMP measures real content at runtime.
    /// A SystemPanelWidthClamper component on the panel root clamps final width
    /// to maxPanelWidth once on Start, after real text is populated. Zero per-frame cost.
    /// </summary>
    private TMP_Text MakeSysRow(Transform parent, string label, string id)
    {
        var rowGo = NewGO("Row_"+id, parent);
        RT(rowGo).sizeDelta = new Vector2(0, _rowHeight);

        var le = rowGo.AddComponent<LayoutElement>();
        le.preferredHeight = _rowHeight;
        le.minHeight       = _rowHeight;
        le.flexibleWidth   = 1f;   // row stretches to fill panel (panel width = widest row)

        var hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
        hlg.padding                = new RectOffset(0,0,0,0);
        hlg.spacing                = 8f;
        hlg.childAlignment         = TextAnchor.MiddleLeft;
        hlg.childControlWidth      = true;
        hlg.childControlHeight     = true;
        hlg.childForceExpandWidth  = false;
        hlg.childForceExpandHeight = true;

        // Label — preferredWidth set to measure the label text so it never clips.
        // Uses _fontSize * chars as a reliable approximation (avoids needing TMP.GetPreferredValues
        // which needs a layout rebuild before the scene is live).
        float labelW = (label.Length + 1) * _fontSize * 0.62f + 4f;  // +1 for colon, 0.62 = avg char ratio
        var lGo = NewGO("Label_"+id, rowGo.transform);
        RT(lGo);
        var lLE = lGo.AddComponent<LayoutElement>();
        lLE.minWidth       = labelW;
        lLE.preferredWidth = labelW;
        lLE.flexibleWidth  = 0f;
        var lt = lGo.AddComponent<TextMeshProUGUI>();
        lt.text = label+":"; lt.color = _labelColor; lt.fontSize = _fontSize;
        lt.alignment = TextAlignmentOptions.MidlineLeft;
        lt.enableWordWrapping = false;
        lt.overflowMode = TextOverflowModes.Overflow;  // never clip the label
        lt.raycastTarget = false;
        if (_font != null) lt.font = _font;

        // Value — no preferredWidth override. TMP reports real content width after Awake
        // populates the text. Panel CSF + root CSF pick this up automatically.
        var vGo = NewGO("Value_"+id, rowGo.transform);
        RT(vGo);
        var vLE = vGo.AddComponent<LayoutElement>();
        vLE.minWidth      = 40f;
        vLE.flexibleWidth = 1f;   // fill remaining row space (stretches with panel)
        var vt = vGo.AddComponent<TextMeshProUGUI>();
        vt.text = "--"; vt.color = _valueColor; vt.fontSize = _fontSize;
        vt.alignment = TextAlignmentOptions.MidlineLeft;
        vt.enableWordWrapping = false;
        vt.overflowMode = TextOverflowModes.Ellipsis;
        vt.raycastTarget = false;
        if (_font != null) vt.font = _font;

        return vt;
    }

    private (GameObject, Object[]) BuildGraphsPanel(Transform parent)
    {
        var go = MakePanel("Graphs", parent);
        MakeHeader(go.transform, "GRAPHS");

        var refs = new Object[6]; // [0-2] RawImages  [3-5] live label TMPs
        string[] titles = { "FPS", "FRAME MS", "RAM MB" };
        string[] ids    = { "Fps", "Frame",    "Ram"    };

        for (int i = 0; i < 3; i++)
        {
            // Title + live value label row
            float lh   = _rowHeight;
            var   lRow = NewGO("GraphLabel_"+ids[i], go.transform);
            RT(lRow).sizeDelta = new Vector2(0, lh);
            var lLE = lRow.AddComponent<LayoutElement>();
            lLE.minHeight = lLE.preferredHeight = lh; lLE.flexibleWidth = 1f;
            var hlg = lRow.AddComponent<HorizontalLayoutGroup>();
            hlg.childControlWidth = hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;
            hlg.spacing = 4f;

            var tGo = NewGO("Title_"+ids[i], lRow.transform);
            RT(tGo);
            tGo.AddComponent<LayoutElement>().flexibleWidth = 1f;
            var tTmp = tGo.AddComponent<TextMeshProUGUI>();
            tTmp.text = titles[i]; tTmp.color = _headerColor; tTmp.fontSize = _fontSize;
            tTmp.fontStyle = FontStyles.Bold; tTmp.alignment = TextAlignmentOptions.MidlineLeft;
            tTmp.enableWordWrapping = false; tTmp.raycastTarget = false;
            if (_font != null) tTmp.font = _font;

            var lGo = NewGO("Live_"+ids[i], lRow.transform);
            RT(lGo);
            lGo.AddComponent<LayoutElement>().flexibleWidth = 0.8f;
            var lTmp = lGo.AddComponent<TextMeshProUGUI>();
            lTmp.text = "--"; lTmp.color = _valueColor; lTmp.fontSize = _fontSize;
            lTmp.alignment = TextAlignmentOptions.MidlineRight;
            lTmp.enableWordWrapping = false; lTmp.raycastTarget = false;
            if (_font != null) lTmp.font = _font;
            refs[3+i] = lTmp;

            // Graph image row — fixed height via LayoutElement
            var iRow = NewGO("GraphImg_"+ids[i], go.transform);
            RT(iRow).sizeDelta = new Vector2(0, _graphHeight);
            var iLE = iRow.AddComponent<LayoutElement>();
            iLE.minHeight = iLE.preferredHeight = _graphHeight; iLE.flexibleWidth = 1f;
            var img = iRow.AddComponent<RawImage>();
            img.color = Color.white; img.raycastTarget = false;
            refs[i] = img;
        }

        return (go, refs);
    }

    // ─────────────────────────────────────────────────────────────────────
    // EDITOR GUI HELPERS
    // ─────────────────────────────────────────────────────────────────────
    private float SH(float y, float pad, float fw, string title)  // section header
    {
        EditorGUI.LabelField(new Rect(pad,y,fw,18),title,EditorStyles.boldLabel);
        EditorGUI.DrawRect(new Rect(pad,y+18,fw,1),new Color(0.3f,0.3f,0.3f,0.6f));
        return y+24;
    }

    private float BRow(float y, float pad, float fw, string label, ref bool val)
    {
        bool nv = EditorGUI.Toggle(new Rect(pad,y+1,16,16),val);
        EditorGUI.LabelField(new Rect(pad+20,y,fw-20,18),label,EditorStyles.label);
        if (nv != val){ val=nv; SavePrefs(); }
        return y+22;
    }

    private Color CRow(float y, float pad, float fw, string label, Color val)
    {
        EditorGUI.LabelField(new Rect(pad,y,fw*0.55f,18),label,EditorStyles.miniLabel);
        return EditorGUI.ColorField(new Rect(pad+fw*0.55f,y+1,fw*0.42f,16),
            GUIContent.none,val,false,true,false);
    }

    private float SRow(float y, float pad, float fw, string label, float val, float min, float max)
    {
        EditorGUI.LabelField(new Rect(pad,y,fw,16),label,EditorStyles.miniLabel);
        return EditorGUI.Slider(new Rect(pad,y+16,fw,18),val,min,max);
    }

    private static void MiniLabel(Rect r, string text)
        => EditorGUI.LabelField(r, text, EditorStyles.miniLabel);

    private void DrawColorPreview(Rect r)
    {
        EditorGUI.DrawRect(r,_bgColor);
        var hs = new GUIStyle(GUI.skin.label){normal={textColor=_headerColor},fontSize=(int)_headerFontSize,fontStyle=FontStyle.Bold};
        var ls = new GUIStyle(GUI.skin.label){normal={textColor=_labelColor}, fontSize=(int)_fontSize};
        var vs = new GUIStyle(GUI.skin.label){normal={textColor=_valueColor}, fontSize=(int)_fontSize};
        GUI.Label(new Rect(r.x+_padding,r.y+4,             180,_headerFontSize+4),"PERFORMANCE",hs);
        GUI.Label(new Rect(r.x+_padding,r.y+_headerFontSize+10,90,_rowHeight),    "FPS:",       ls);
        GUI.Label(new Rect(r.x+r.width*0.6f,r.y+_headerFontSize+10,60,_rowHeight),"144",        vs);
    }

    private void DrawThresholdBar(Rect r, float ok, float bad, float max, string unit)
    {
        EditorGUI.DrawRect(r,new Color(0.15f,0.15f,0.15f));
        float okT=Mathf.Clamp01(ok/max), badT=Mathf.Clamp01(bad/max);
        EditorGUI.DrawRect(new Rect(r.x,             r.y,r.width*okT,        r.height),new Color(0.28f,0.72f,0.28f,0.8f));
        EditorGUI.DrawRect(new Rect(r.x+r.width*okT, r.y,r.width*(badT-okT), r.height),new Color(0.80f,0.74f,0.20f,0.8f));
        EditorGUI.DrawRect(new Rect(r.x+r.width*badT,r.y,r.width*(1f-badT),  r.height),new Color(0.80f,0.25f,0.25f,0.8f));
        GUI.Label(r,$"  {ok:F0} {unit} → {bad:F0} {unit}",
            new GUIStyle(EditorStyles.miniLabel){normal={textColor=Color.white}});
    }

    // ─────────────────────────────────────────────────────────────────────
    // PREFS
    // ─────────────────────────────────────────────────────────────────────
    private void SavePrefs()
    {
        EditorPrefs.SetBool (PP+"useAveraging",   _useAveraging);
        EditorPrefs.SetInt  (PP+"avgSampleCount", _avgSampleCount);
        EditorPrefs.SetBool (PP+"enableStats",    _enableStats);
        EditorPrefs.SetBool (PP+"enableNetwork",  _enableNetwork);
        EditorPrefs.SetBool (PP+"enableGraphs",   _enableGraphs);
        EditorPrefs.SetBool (PP+"enableSystem",   _enableSystem);
        EditorPrefs.SetBool (PP+"showFps",        _showFps);
        EditorPrefs.SetBool (PP+"showFrameTime",  _showFrameTime);
        EditorPrefs.SetBool (PP+"showCpu",        _showCpu);
        EditorPrefs.SetBool (PP+"showGpu",        _showGpu);
        EditorPrefs.SetBool (PP+"showRam",        _showRam);
        EditorPrefs.SetBool (PP+"showGpuMem",     _showGpuMem);
        EditorPrefs.SetBool (PP+"showDrawCalls",  _showDrawCalls);
        EditorPrefs.SetBool (PP+"showTriangles",  _showTriangles);
        EditorPrefs.SetBool (PP+"showVertices",   _showVertices);
        EditorPrefs.SetBool (PP+"showSetPass",    _showSetPass);
        EditorPrefs.SetBool (PP+"showGcAlloc",    _showGcAlloc);
        EditorPrefs.SetBool (PP+"showBatches",    _showBatches);
        EditorPrefs.SetFloat(PP+"updateInterval", _updateInterval);
        EditorPrefs.SetFloat(PP+"fpsBad",         _fpsBad);
        EditorPrefs.SetFloat(PP+"fpsGood",        _fpsGood);
        EditorPrefs.SetInt  (PP+"pingBad",        _pingBad);
        EditorPrefs.SetInt  (PP+"pingOk",         _pingOk);
        EditorPrefs.SetFloat(PP+"packetLossBad",  _packetLossBad);
        EditorPrefs.SetFloat(PP+"packetLossOk",   _packetLossOk);
    }

    private void LoadPrefs()
    {
        if (_settingsLoaded) return;
        _settingsLoaded  = true;
        _useAveraging    = EditorPrefs.GetBool (PP+"useAveraging",   true);
        _avgSampleCount  = EditorPrefs.GetInt  (PP+"avgSampleCount", 60);
        _enableStats     = EditorPrefs.GetBool (PP+"enableStats",    true);
        _enableNetwork   = EditorPrefs.GetBool (PP+"enableNetwork",  true);
        _enableGraphs    = EditorPrefs.GetBool (PP+"enableGraphs",   true);
        _enableSystem    = EditorPrefs.GetBool (PP+"enableSystem",   true);
        _showFps         = EditorPrefs.GetBool (PP+"showFps",        true);
        _showFrameTime   = EditorPrefs.GetBool (PP+"showFrameTime",  true);
        _showCpu         = EditorPrefs.GetBool (PP+"showCpu",        true);
        _showGpu         = EditorPrefs.GetBool (PP+"showGpu",        true);
        _showRam         = EditorPrefs.GetBool (PP+"showRam",        true);
        _showGpuMem      = EditorPrefs.GetBool (PP+"showGpuMem",     true);
        _showDrawCalls   = EditorPrefs.GetBool (PP+"showDrawCalls",  true);
        _showTriangles   = EditorPrefs.GetBool (PP+"showTriangles",  true);
        _showVertices    = EditorPrefs.GetBool (PP+"showVertices",   false);
        _showSetPass     = EditorPrefs.GetBool (PP+"showSetPass",    true);
        _showGcAlloc     = EditorPrefs.GetBool (PP+"showGcAlloc",    true);
        _showBatches     = EditorPrefs.GetBool (PP+"showBatches",    false);
        _updateInterval  = EditorPrefs.GetFloat(PP+"updateInterval", 0.1f);
        _fpsBad          = EditorPrefs.GetFloat(PP+"fpsBad",         30f);
        _fpsGood         = EditorPrefs.GetFloat(PP+"fpsGood",        60f);
        _pingBad         = EditorPrefs.GetInt  (PP+"pingBad",        150);
        _pingOk          = EditorPrefs.GetInt  (PP+"pingOk",         80);
        _packetLossBad   = EditorPrefs.GetFloat(PP+"packetLossBad",  10f);
        _packetLossOk    = EditorPrefs.GetFloat(PP+"packetLossOk",   2f);
    }

    private void ResetSettingsToDefaults()
    {
        _useAveraging=true;_avgSampleCount=60;_updateInterval=0.1f;
        _enableStats=true;_enableNetwork=true;_enableGraphs=true;_enableSystem=true;
        _showFps=true;_showFrameTime=true;_showCpu=true;_showGpu=true;
        _showRam=true;_showGpuMem=true;_showDrawCalls=true;_showTriangles=true;
        _showVertices=false;_showSetPass=true;_showGcAlloc=true;_showBatches=false;
        _fpsBad=30f;_fpsGood=60f;_pingBad=150;_pingOk=80;_packetLossBad=10f;_packetLossOk=2f;
        SavePrefs(); Repaint();
    }

    private static GameObject NewGO(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(go, "Create "+name);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static RectTransform RT(GameObject go) => go.GetComponent<RectTransform>();
}

} // namespace LazyCat.PerformanceSystem
#endif
