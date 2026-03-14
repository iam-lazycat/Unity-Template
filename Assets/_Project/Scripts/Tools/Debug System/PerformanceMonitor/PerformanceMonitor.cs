using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;
using Unity.Profiling;

namespace LazyCat.PerformanceSystem
{

/// <summary>
/// Performance + Network monitor.
/// Panels: Off → Stats → Network → Graphs → System → Off
///
/// NETWORK HOOKUP (any SDK):
///   1. Implement INetworkStatsProvider for your netcode package.
///   2. Call PerformanceMonitor.RegisterNetworkProvider(yourProvider) on session start.
///   3. Call PerformanceMonitor.UnregisterNetworkProvider() on session end.
///
/// STAT TOGGLES — call SetStatVisibility() or use the editor window Settings tab.
/// </summary>
[AddComponentMenu("Tools/LazyCat/Performance System/Performance Monitor")]
public class PerformanceMonitor : MonoBehaviour
{
    public enum MonitorState { Off, Stats, Network, Graphs, System }

    // ─────────────────────────────────────────────────────────────────────
    // STATIC BRAIN  (survives scene loads)
    // ─────────────────────────────────────────────────────────────────────

    public static class Brain
    {
        public static MonitorState State = MonitorState.Off;

        // Perf stats
        public static float Fps;
        public static float FrameMs;
        public static float CpuMs;
        public static float GpuMs;
        public static float RamMB;
        public static float GpuMemMB;
        public static int   DrawCalls;
        public static int   Triangles;
        public static int   Vertices;
        public static int   SetPassCalls;
        public static float GcAllocKB;
        public static int   BatchesCount;

        // Graphs (3 separate histories)
        public static float[] FpsHistory    = null;
        public static float[] FrameMsHistory = null;
        public static float[] RamHistory    = null;
        public static int     HistoryIndex  = 0;

        public static Color32[] FpsPixels    = null;
        public static Color32[] FramePixels  = null;
        public static Color32[] RamPixels    = null;
        public static Texture2D FpsTex       = null;
        public static Texture2D FrameTex     = null;
        public static Texture2D RamTex       = null;
        public static int       GraphWidth   = 256;
        public static int       GraphHeight  = 60;

        // Network
        public static NetworkStatsData NetStats = NetworkStatsData.Default;

        public static float Timer = 0f;
    }

    private static INetworkStatsProvider _netProvider;

    // ─────────────────────────────────────────────────────────────────────
    // RUNTIME CONFIG
    // ─────────────────────────────────────────────────────────────────────

    private bool  _useAveraging   = true;
    private int   _avgSampleCount = 60;
    private float _fpsBad         = 30f;
    private float _fpsGood        = 60f;
    private int   _pingBad        = 150;
    private int   _pingOk         = 80;
    private float _packetLossBad  = 10f;
    private float _packetLossOk   = 2f;

    // Per-stat visibility
    private bool _showFps         = true;
    private bool _showFrameTime   = true;
    private bool _showCpu         = true;
    private bool _showGpu         = true;
    private bool _showRam         = true;
    private bool _showGpuMem      = true;
    private bool _showDrawCalls   = true;
    private bool _showTriangles   = true;
    private bool _showVertices    = false;
    private bool _showSetPass      = true;
    private bool _showGcAlloc     = true;
    private bool _showBatches     = false;

    // Panel visibility
    private bool _enableStats   = true;
    private bool _enableNetwork = true;
    private bool _enableGraphs  = true;
    private bool _enableSystem  = true;

    // Averaging
    private float[] _fpsBuffer;
    private int     _bufferIdx;
    private int     _bufferFilled;

    // ─────────────────────────────────────────────────────────────────────
    // PUBLIC SETTERS  (called from editor window)
    // ─────────────────────────────────────────────────────────────────────

    public void SetAveraging(bool enabled, int sampleCount)
    {
        _useAveraging   = enabled;
        _avgSampleCount = Mathf.Max(2, sampleCount);
        _fpsBuffer      = new float[_avgSampleCount];
        _bufferIdx = _bufferFilled = 0;
    }

    public void SetFpsThresholds(float bad, float good)           { _fpsBad = bad; _fpsGood = good; }
    public void SetPingThresholds(int ok, int bad)                { _pingOk = ok; _pingBad = bad; }
    public void SetPacketLossThresholds(float ok, float bad)      { _packetLossOk = ok; _packetLossBad = bad; }

    public void SetPanelVisibility(bool stats, bool network, bool graphs, bool system)
    {
        _enableStats   = stats;
        _enableNetwork = network;
        _enableGraphs  = graphs;
        _enableSystem  = system;

        // If current state is now disabled, turn off
        if (!_enableStats   && Brain.State == MonitorState.Stats)   Brain.State = MonitorState.Off;
        if (!_enableNetwork && Brain.State == MonitorState.Network) Brain.State = MonitorState.Off;
        if (!_enableGraphs  && Brain.State == MonitorState.Graphs)  Brain.State = MonitorState.Off;
        if (!_enableSystem  && Brain.State == MonitorState.System)  Brain.State = MonitorState.Off;
        ApplyStateToUI(Brain.State);
    }

    public void SetStatVisibility(
        bool fps, bool frameTime, bool cpu, bool gpu, bool ram, bool gpuMem,
        bool drawCalls, bool triangles, bool vertices, bool setPass, bool gcAlloc, bool batches)
    {
        _showFps       = fps;       _showFrameTime = frameTime;
        _showCpu       = cpu;       _showGpu       = gpu;
        _showRam       = ram;       _showGpuMem    = gpuMem;
        _showDrawCalls = drawCalls; _showTriangles = triangles;
        _showVertices  = vertices;  _showSetPass   = setPass;
        _showGcAlloc   = gcAlloc;   _showBatches   = batches;
        RebuildStatRows();
    }

    public static void RegisterNetworkProvider(INetworkStatsProvider provider)
    {
        _netProvider = provider;
        Debug.Log($"[PerformanceMonitor] Network provider registered: {provider?.GetType().Name}");
    }

    public static void UnregisterNetworkProvider()
    {
        Debug.Log("[PerformanceMonitor] Network provider unregistered.");
        _netProvider = null;
    }

    // ─────────────────────────────────────────────────────────────────────
    // INSPECTOR  — serialized refs
    // ─────────────────────────────────────────────────────────────────────

    [Header("Input")]
    [Tooltip("Drag any InputActionReference here. No PlayerInput needed.")]
    [SerializeField] private InputActionReference toggleAction;

    [Header("Panels")]
    [SerializeField] private GameObject statsPanel;
    [SerializeField] private GameObject statsBg;
    [SerializeField] private GameObject graphsPanel;
    [SerializeField] private GameObject graphsBg;
    [SerializeField] private GameObject networkPanel;
    [SerializeField] private GameObject networkBg;
    [SerializeField] private GameObject systemPanel;
    [SerializeField] private GameObject systemBg;

    [Header("Stat Values  (Stats panel)")]
    [SerializeField] private TextMeshProUGUI fpsValue;
    [SerializeField] private TextMeshProUGUI frameTimeValue;
    [SerializeField] private TextMeshProUGUI cpuValue;
    [SerializeField] private TextMeshProUGUI gpuValue;
    [SerializeField] private TextMeshProUGUI ramValue;
    [SerializeField] private TextMeshProUGUI gpuMemValue;
    [SerializeField] private TextMeshProUGUI drawCallsValue;
    [SerializeField] private TextMeshProUGUI trianglesValue;
    [SerializeField] private TextMeshProUGUI verticesValue;
    [SerializeField] private TextMeshProUGUI setPassValue;
    [SerializeField] private TextMeshProUGUI gcAllocValue;
    [SerializeField] private TextMeshProUGUI batchesValue;

    // Rows (GameObjects) for show/hide per stat
    [Header("Stat Rows  (for per-stat toggle)")]
    [SerializeField] private GameObject rowFps;
    [SerializeField] private GameObject rowFrameTime;
    [SerializeField] private GameObject rowCpu;
    [SerializeField] private GameObject rowGpu;
    [SerializeField] private GameObject rowRam;
    [SerializeField] private GameObject rowGpuMem;
    [SerializeField] private GameObject rowDrawCalls;
    [SerializeField] private GameObject rowTriangles;
    [SerializeField] private GameObject rowVertices;
    [SerializeField] private GameObject rowSetPass;
    [SerializeField] private GameObject rowGcAlloc;
    [SerializeField] private GameObject rowBatches;

    [Header("Network Values  (Network panel)")]
    [SerializeField] private TextMeshProUGUI netRoleValue;
    [SerializeField] private TextMeshProUGUI netPingValue;
    [SerializeField] private TextMeshProUGUI netPacketLossValue;
    [SerializeField] private TextMeshProUGUI netBytesInValue;
    [SerializeField] private TextMeshProUGUI netBytesOutValue;
    [SerializeField] private TextMeshProUGUI netPacketsInValue;
    [SerializeField] private TextMeshProUGUI netPacketsOutValue;
    [SerializeField] private TextMeshProUGUI netPlayersValue;
    [SerializeField] private TextMeshProUGUI netSessionValue;
    [SerializeField] private TextMeshProUGUI netCustomValue;

    [Header("Graphs")]
    [SerializeField] private RawImage fpsGraphImage;
    [SerializeField] private RawImage frameGraphImage;
    [SerializeField] private RawImage ramGraphImage;
    [SerializeField] private TextMeshProUGUI fpsGraphLabel;
    [SerializeField] private TextMeshProUGUI frameGraphLabel;
    [SerializeField] private TextMeshProUGUI ramGraphLabel;
    [SerializeField] private int graphWidth  = 256;
    [SerializeField] private int graphHeight = 60;

    [Header("System Info")]
    [SerializeField] private TextMeshProUGUI sysDeviceValue;
    [SerializeField] private TextMeshProUGUI sysGpuValue;
    [SerializeField] private TextMeshProUGUI sysOsValue;
    [SerializeField] private TextMeshProUGUI sysCpuValue;
    [SerializeField] private TextMeshProUGUI sysRamValue;
    [SerializeField] private TextMeshProUGUI sysResValue;
    [SerializeField] private TextMeshProUGUI sysApiValue;
    [SerializeField] private TextMeshProUGUI sysBuildValue;
    [SerializeField] private TextMeshProUGUI sysUnityValue;

    [Header("Settings")]
    [Tooltip("Stats refresh rate in seconds.")]
    [SerializeField] public float updateInterval = 0.1f;

    [Header("System Panel")]
    [Tooltip("Root RectTransform of the entire monitor UI (PerformanceMonitor_Root).")]
    [SerializeField] private RectTransform monitorRoot;
    [Tooltip("Hard cap on system panel width so absurdly long device names don't go off screen.")]
    [SerializeField] private float maxSystemPanelWidth = 420f;

    // ─────────────────────────────────────────────────────────────────────
    // COLORS
    // ─────────────────────────────────────────────────────────────────────

    private static readonly Color32 GraphBgCol   = new Color32(12,  12,  12,  255);
    private static readonly Color32 ColGreen     = new Color32(100, 220, 100, 255);
    private static readonly Color32 ColYellow    = new Color32(220, 200, 80,  255);
    private static readonly Color32 ColRed       = new Color32(220, 80,  80,  255);
    private static readonly Color32 ColBlue      = new Color32(80,  160, 220, 255);
    private static readonly Color32 ColOrange    = new Color32(220, 140, 60,  255);
    private static readonly Color32 ColGridLine  = new Color32(35,  35,  35,  255);
    private static readonly Color   TextGreen    = new Color(0.39f, 0.86f, 0.39f);
    private static readonly Color   TextYellow   = new Color(0.86f, 0.78f, 0.31f);
    private static readonly Color   TextRed      = new Color(0.86f, 0.31f, 0.31f);
    private static readonly Color   TextBlue     = new Color(0.31f, 0.63f, 0.86f);
    private static readonly Color   TextGray     = new Color(0.55f, 0.55f, 0.55f);

    // ─────────────────────────────────────────────────────────────────────
    // PROFILER RECORDERS
    // ─────────────────────────────────────────────────────────────────────

    private ProfilerRecorder _cpuRecorder;
    private ProfilerRecorder _drawCallsRecorder;
    private ProfilerRecorder _trianglesRecorder;
    private ProfilerRecorder _verticesRecorder;
    private ProfilerRecorder _setPassRecorder;
    private ProfilerRecorder _gcAllocRecorder;
    private ProfilerRecorder _batchesRecorder;

    private readonly FrameTiming[]             _frameTimings = new FrameTiming[1];
    private readonly System.Text.StringBuilder _sb           = new System.Text.StringBuilder(128);

    // ─────────────────────────────────────────────────────────────────────
    // LIFECYCLE
    // ─────────────────────────────────────────────────────────────────────

    private void Awake()
    {
        Brain.GraphWidth  = graphWidth;
        Brain.GraphHeight = graphHeight;

        InitHistory(ref Brain.FpsHistory,    graphWidth);
        InitHistory(ref Brain.FrameMsHistory, graphWidth);
        InitHistory(ref Brain.RamHistory,    graphWidth);
        InitGraphTex(ref Brain.FpsTex,    ref Brain.FpsPixels,    graphWidth, graphHeight);
        InitGraphTex(ref Brain.FrameTex,  ref Brain.FramePixels,  graphWidth, graphHeight);
        InitGraphTex(ref Brain.RamTex,    ref Brain.RamPixels,    graphWidth, graphHeight);

        if (fpsGraphImage   != null) fpsGraphImage.texture   = Brain.FpsTex;
        if (frameGraphImage != null) frameGraphImage.texture = Brain.FrameTex;
        if (ramGraphImage   != null) ramGraphImage.texture   = Brain.RamTex;

        PopulateSystemInfo();
        RebuildStatRows();
        ApplyStateToUI(Brain.State);
    }

    private System.Collections.IEnumerator Start()
    {
        // Wait one frame so Unity's layout system has processed Awake() text population,
        // then force a rebuild so the system panel CSF measures real content width,
        // then clamp the root to maxSystemPanelWidth if needed.
        yield return null;
        ClampSystemPanelWidth();
    }

    /// <summary>
    /// Forces the system panel's layout to rebuild with real content (populated in Awake),
    /// then clamps the root RectTransform width to maxSystemPanelWidth.
    /// Called once from Start() — zero per-frame cost.
    /// </summary>
    private void ClampSystemPanelWidth()
    {
        if (monitorRoot == null || systemPanel == null) return;

        // Force immediate layout rebuild on the system panel subtree
        UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(
            systemPanel.GetComponent<RectTransform>());

        // The root CSF now has a preferredWidth from the system panel.
        // Clamp it so it never exceeds the configured max.
        float currentW = monitorRoot.sizeDelta.x;
        if (currentW > maxSystemPanelWidth)
            monitorRoot.sizeDelta = new Vector2(maxSystemPanelWidth, monitorRoot.sizeDelta.y);
    }

    private static void InitHistory(ref float[] arr, int width)
    {
        if (arr == null) arr = new float[width];
    }

    private static void InitGraphTex(ref Texture2D tex, ref Color32[] pixels, int w, int h)
    {
        if (tex != null) return;
        pixels = new Color32[w * h];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = GraphBgCol;
        tex            = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.SetPixels32(pixels);
        tex.Apply(false);
        DontDestroyOnLoad(tex);
    }

    private void OnEnable()
    {
        _cpuRecorder       = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread",      15);
        _drawCallsRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Draw Calls Count", 15);
        _trianglesRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Triangles Count",  15);
        _verticesRecorder  = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Vertices Count",   15);
        _setPassRecorder   = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "SetPass Calls Count", 15);
        _gcAllocRecorder   = ProfilerRecorder.StartNew(ProfilerCategory.Memory,   "GC Allocated In Frame", 15);
        _batchesRecorder   = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Batches Count",    15);
        BindAction(true);
    }

    private void OnDisable()
    {
        BindAction(false);
        _cpuRecorder.Dispose();       _drawCallsRecorder.Dispose();
        _trianglesRecorder.Dispose(); _verticesRecorder.Dispose();
        _setPassRecorder.Dispose();   _gcAllocRecorder.Dispose();
        _batchesRecorder.Dispose();
    }

    private void BindAction(bool subscribe)
    {
        if (toggleAction?.action == null)
        {
            if (subscribe) Debug.LogWarning("[PerformanceMonitor] No Toggle Action assigned.");
            return;
        }
        var action = toggleAction.action;
        if (subscribe) { action.performed += OnToggle; action.Enable(); }
        else             action.performed -= OnToggle;
    }

    private void OnToggle(InputAction.CallbackContext ctx) => CycleState();

    // ─────────────────────────────────────────────────────────────────────
    // UPDATE
    // ─────────────────────────────────────────────────────────────────────

    private void Update()
    {
        if (Brain.State == MonitorState.Off) return;

        Brain.Timer += Time.unscaledDeltaTime;
        if (Brain.Timer < updateInterval) return;
        Brain.Timer = 0f;

        SampleStats();

        switch (Brain.State)
        {
            case MonitorState.Stats:   RefreshStatTexts(); break;
            case MonitorState.Network: SampleNetwork(); RefreshNetworkTexts(); break;
            case MonitorState.Graphs:  RefreshAllGraphs(); break;
            case MonitorState.System:  /* static, populated once in Awake */ break;
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // STATE MACHINE
    // ─────────────────────────────────────────────────────────────────────

    private void CycleState()
    {
        MonitorState next = Brain.State;
        // Cycle through only enabled panels
        int attempts = 0;
        do
        {
            next = next switch
            {
                MonitorState.Off     => MonitorState.Stats,
                MonitorState.Stats   => MonitorState.Network,
                MonitorState.Network => MonitorState.Graphs,
                MonitorState.Graphs  => MonitorState.System,
                _                    => MonitorState.Off
            };
            attempts++;
        }
        while (attempts < 5 && !IsPanelEnabled(next) && next != MonitorState.Off);

        Brain.State = next;
        ApplyStateToUI(Brain.State);
    }

    private bool IsPanelEnabled(MonitorState s) => s switch
    {
        MonitorState.Stats   => _enableStats,
        MonitorState.Network => _enableNetwork,
        MonitorState.Graphs  => _enableGraphs,
        MonitorState.System  => _enableSystem,
        _                    => true
    };

    private void ApplyStateToUI(MonitorState state)
    {
        SetPanel(statsPanel,   statsBg,   state == MonitorState.Stats);
        SetPanel(networkPanel, networkBg, state == MonitorState.Network);
        SetPanel(graphsPanel,  graphsBg,  state == MonitorState.Graphs);
        SetPanel(systemPanel,  systemBg,  state == MonitorState.System);
    }

    private static void SetPanel(GameObject panel, GameObject bg, bool active)
    {
        if (panel != null) panel.SetActive(active);
        if (bg    != null) bg.SetActive(active);
    }

    // ─────────────────────────────────────────────────────────────────────
    // SAMPLING
    // ─────────────────────────────────────────────────────────────────────

    private void SampleStats()
    {
        float dt     = Time.unscaledDeltaTime;
        float rawFps = dt > 0f ? 1f / dt : 0f;

        if (_useAveraging && _fpsBuffer != null)
        {
            _fpsBuffer[_bufferIdx] = rawFps;
            _bufferIdx = (_bufferIdx + 1) % _avgSampleCount;
            if (_bufferFilled < _avgSampleCount) _bufferFilled++;
            float sum = 0f;
            for (int i = 0; i < _bufferFilled; i++) sum += _fpsBuffer[i];
            Brain.Fps = sum / _bufferFilled;
        }
        else Brain.Fps = rawFps;

        Brain.FrameMs   = dt * 1000f;
        Brain.CpuMs     = _cpuRecorder.Valid       ? _cpuRecorder.LastValue / 1_000_000f : 0f;
        Brain.GcAllocKB = _gcAllocRecorder.Valid   ? _gcAllocRecorder.LastValue / 1024f  : 0f;
        Brain.DrawCalls = _drawCallsRecorder.Valid  ? (int)_drawCallsRecorder.LastValue  : 0;
        Brain.Triangles = _trianglesRecorder.Valid  ? (int)_trianglesRecorder.LastValue  : 0;
        Brain.Vertices  = _verticesRecorder.Valid   ? (int)_verticesRecorder.LastValue   : 0;
        Brain.SetPassCalls = _setPassRecorder.Valid ? (int)_setPassRecorder.LastValue    : 0;
        Brain.BatchesCount = _batchesRecorder.Valid ? (int)_batchesRecorder.LastValue    : 0;

        FrameTimingManager.CaptureFrameTimings();
        uint captured = FrameTimingManager.GetLatestTimings(1, _frameTimings);
        Brain.GpuMs = captured > 0 ? (float)_frameTimings[0].gpuFrameTime : 0f;

        Brain.RamMB   = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / 1_048_576f;
        Brain.GpuMemMB = SystemInfo.graphicsMemorySize; // static, but fine as approx
    }

    private void SampleNetwork()
    {
        Brain.NetStats = _netProvider != null ? _netProvider.GetStats() : NetworkStatsData.Default;
    }

    // ─────────────────────────────────────────────────────────────────────
    // REFRESH  — Stats
    // ─────────────────────────────────────────────────────────────────────

    private void RefreshStatTexts()
    {
        if (_showFps       && fpsValue       != null) { fpsValue.color = FpsColor(Brain.Fps); SetTMP(fpsValue, Mathf.RoundToInt(Brain.Fps).ToString()); }
        if (_showFrameTime && frameTimeValue != null) SetTMP(frameTimeValue, FloatStr(Brain.FrameMs, "ms"));
        if (_showCpu       && cpuValue       != null) SetTMP(cpuValue,       Brain.CpuMs > 0f  ? FloatStr(Brain.CpuMs,  "ms") : "N/A");
        if (_showGpu       && gpuValue       != null) SetTMP(gpuValue,       Brain.GpuMs > 0f  ? FloatStr(Brain.GpuMs,  "ms") : "N/A");
        if (_showRam       && ramValue       != null) SetTMP(ramValue,       FloatStr(Brain.RamMB, "MB"));
        if (_showGpuMem    && gpuMemValue    != null) SetTMP(gpuMemValue,    $"{Brain.GpuMemMB} MB");
        if (_showDrawCalls && drawCallsValue != null) SetTMP(drawCallsValue, Brain.DrawCalls.ToString());
        if (_showTriangles && trianglesValue != null) SetTMP(trianglesValue, CompactInt(Brain.Triangles));
        if (_showVertices  && verticesValue  != null) SetTMP(verticesValue,  CompactInt(Brain.Vertices));
        if (_showSetPass   && setPassValue   != null) SetTMP(setPassValue,   Brain.SetPassCalls.ToString());
        if (_showGcAlloc   && gcAllocValue   != null)
        {
            if (gcAllocValue != null)
            {
                gcAllocValue.color = Brain.GcAllocKB > 512f ? TextRed : Brain.GcAllocKB > 50f ? TextYellow : TextGreen;
                SetTMP(gcAllocValue, Brain.GcAllocKB > 0 ? FloatStr(Brain.GcAllocKB, "KB") : "0 B");
            }
        }
        if (_showBatches   && batchesValue   != null) SetTMP(batchesValue, Brain.BatchesCount.ToString());
    }

    // ─────────────────────────────────────────────────────────────────────
    // REFRESH  — Network
    // ─────────────────────────────────────────────────────────────────────

    private void RefreshNetworkTexts()
    {
        var d = Brain.NetStats;

        if (_netProvider == null)
        {
            SetGray(netRoleValue,       "No Provider");
            SetGray(netPingValue,       "--");
            SetGray(netPacketLossValue, "--");
            SetGray(netBytesInValue,    "--");
            SetGray(netBytesOutValue,   "--");
            SetGray(netPacketsInValue,  "--");
            SetGray(netPacketsOutValue, "--");
            SetGray(netPlayersValue,    "--");
            SetGray(netSessionValue,    "--");
            if (netCustomValue != null)
            { netCustomValue.color = TextGray; SetTMP(netCustomValue, "Call RegisterNetworkProvider()"); }
            return;
        }

        if (netRoleValue != null)
        { netRoleValue.color = d.IsConnected ? TextGreen : TextGray; SetTMP(netRoleValue, d.Role ?? "Unknown"); }

        if (netPingValue != null)
        {
            if (d.PingMs < 0) SetGray(netPingValue, "N/A");
            else
            {
                netPingValue.color = d.PingMs < _pingOk ? TextGreen : d.PingMs < _pingBad ? TextYellow : TextRed;
                SetTMP(netPingValue, $"{d.PingMs} ms");
            }
        }

        if (netPacketLossValue != null)
        {
            if (d.PacketLossPct < 0) SetGray(netPacketLossValue, "N/A");
            else
            {
                netPacketLossValue.color = d.PacketLossPct < _packetLossOk ? TextGreen
                    : d.PacketLossPct < _packetLossBad ? TextYellow : TextRed;
                SetTMP(netPacketLossValue, $"{d.PacketLossPct:F1}%");
            }
        }

        SetColored(netBytesInValue,    BytesStr(d.BytesInPerSec)   + "/s", TextBlue);
        SetColored(netBytesOutValue,   BytesStr(d.BytesOutPerSec)  + "/s", TextBlue);
        SetColored(netPacketsInValue,  $"{d.PacketsInPerSec:F0} pkt/s",    TextGreen);
        SetColored(netPacketsOutValue, $"{d.PacketsOutPerSec:F0} pkt/s",   TextGreen);

        if (netPlayersValue != null) SetTMP(netPlayersValue, d.ConnectedPlayers >= 0 ? d.ConnectedPlayers.ToString() : "N/A");
        if (netSessionValue != null) SetTMP(netSessionValue, !string.IsNullOrEmpty(d.SessionName) ? d.SessionName : "N/A");

        if (netCustomValue != null)
        {
            if (d.CustomStats != null && d.CustomStats.Count > 0)
            {
                _sb.Clear();
                foreach (var (key, val) in d.CustomStats) { _sb.Append(key); _sb.Append(": "); _sb.AppendLine(val); }
                netCustomValue.color = TextGreen;
                SetTMP(netCustomValue, _sb.ToString().TrimEnd());
            }
            else { netCustomValue.color = TextGray; SetTMP(netCustomValue, string.Empty); }
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // REFRESH  — Graphs (3 mini-graphs)
    // ─────────────────────────────────────────────────────────────────────

    private void RefreshAllGraphs()
    {
        Brain.FpsHistory[Brain.HistoryIndex]     = Brain.Fps;
        Brain.FrameMsHistory[Brain.HistoryIndex] = Brain.FrameMs;
        Brain.RamHistory[Brain.HistoryIndex]     = Brain.RamMB;
        Brain.HistoryIndex = (Brain.HistoryIndex + 1) % Brain.GraphWidth;

        PaintFpsGraph();
        PaintFrameGraph();
        PaintRamGraph();

        // Live labels
        if (fpsGraphLabel   != null) { fpsGraphLabel.color   = FpsColor(Brain.Fps);      fpsGraphLabel.text   = $"{Mathf.RoundToInt(Brain.Fps)} fps"; }
        if (frameGraphLabel != null) { frameGraphLabel.color = TextYellow;                frameGraphLabel.text = $"{Brain.FrameMs:F1} ms"; }
        if (ramGraphLabel   != null) { ramGraphLabel.color   = TextBlue;                  ramGraphLabel.text   = $"{Brain.RamMB:F0} MB"; }
    }

    private void PaintFpsGraph()
    {
        float maxV = 144f;
        for (int i = 0; i < Brain.GraphWidth; i++) if (Brain.FpsHistory[i] > maxV) maxV = Brain.FpsHistory[i];
        PaintGraph(Brain.FpsPixels, Brain.FpsTex, Brain.FpsHistory, maxV,
            fps => fps >= _fpsGood ? ColGreen : fps >= _fpsBad ? ColYellow : ColRed);
    }

    private void PaintFrameGraph()
    {
        float maxV = 33.3f; // default 30fps target = 33ms
        for (int i = 0; i < Brain.GraphWidth; i++) if (Brain.FrameMsHistory[i] > maxV) maxV = Brain.FrameMsHistory[i];
        float bad  = 1000f / _fpsBad;
        float good = 1000f / _fpsGood;
        PaintGraph(Brain.FramePixels, Brain.FrameTex, Brain.FrameMsHistory, maxV,
            ms => ms <= good ? ColGreen : ms <= bad ? ColYellow : ColRed);
    }

    private void PaintRamGraph()
    {
        float maxV = 512f;
        for (int i = 0; i < Brain.GraphWidth; i++) if (Brain.RamHistory[i] > maxV) maxV = Brain.RamHistory[i];
        PaintGraph(Brain.RamPixels, Brain.RamTex, Brain.RamHistory, maxV, _ => ColBlue);
    }

    private void PaintGraph(Color32[] pixels, Texture2D tex, float[] history, float maxVal, System.Func<float, Color32> colorFn)
    {
        int w = Brain.GraphWidth, h = Brain.GraphHeight;
        for (int i = 0; i < pixels.Length; i++) pixels[i] = GraphBgCol;

        // Grid lines at 25%, 50%, 75%
        DrawGridLine(pixels, w, h, (int)(h * 0.25f));
        DrawGridLine(pixels, w, h, (int)(h * 0.50f));
        DrawGridLine(pixels, w, h, (int)(h * 0.75f));

        for (int x = 0; x < w; x++)
        {
            int     si  = (Brain.HistoryIndex + x) % w;
            float   val = history[si];
            int     ph  = Mathf.Clamp(Mathf.RoundToInt((val / maxVal) * h), 0, h);
            Color32 col = colorFn(val);
            for (int y = 0; y < ph; y++)
                pixels[y * w + x] = col;
        }

        tex.SetPixels32(pixels);
        tex.Apply(false);
    }

    private static void DrawGridLine(Color32[] pixels, int w, int h, int y)
    {
        if (y < 0 || y >= h) return;
        int row = y * w;
        for (int x = 0; x < w; x++) pixels[row + x] = ColGridLine;
    }

    // ─────────────────────────────────────────────────────────────────────
    // SYSTEM INFO  (populated once)
    // ─────────────────────────────────────────────────────────────────────

    private void PopulateSystemInfo()
    {
        SetTMPSafe(sysDeviceValue, SystemInfo.deviceModel);
        SetTMPSafe(sysGpuValue,    $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB)");
        SetTMPSafe(sysOsValue,     SystemInfo.operatingSystem);
        SetTMPSafe(sysCpuValue,    $"{SystemInfo.processorType}  ×{SystemInfo.processorCount}");
        SetTMPSafe(sysRamValue,    $"{SystemInfo.systemMemorySize} MB");
        SetTMPSafe(sysResValue,    $"{Screen.currentResolution.width}×{Screen.currentResolution.height}  @{Screen.currentResolution.refreshRateRatio.value:F0}Hz");
        SetTMPSafe(sysApiValue,    SystemInfo.graphicsDeviceVersion);
        SetTMPSafe(sysBuildValue,  $"{Application.productName}  v{Application.version}  ({(Debug.isDebugBuild ? "Debug" : "Release")})");
        SetTMPSafe(sysUnityValue,  Application.unityVersion);
    }

    // ─────────────────────────────────────────────────────────────────────
    // STAT ROW VISIBILITY
    // ─────────────────────────────────────────────────────────────────────

    private void RebuildStatRows()
    {
        SetRow(rowFps,       _showFps);
        SetRow(rowFrameTime, _showFrameTime);
        SetRow(rowCpu,       _showCpu);
        SetRow(rowGpu,       _showGpu);
        SetRow(rowRam,       _showRam);
        SetRow(rowGpuMem,    _showGpuMem);
        SetRow(rowDrawCalls, _showDrawCalls);
        SetRow(rowTriangles, _showTriangles);
        SetRow(rowVertices,  _showVertices);
        SetRow(rowSetPass,   _showSetPass);
        SetRow(rowGcAlloc,   _showGcAlloc);
        SetRow(rowBatches,   _showBatches);
    }

    private static void SetRow(GameObject row, bool active)
    { if (row != null) row.SetActive(active); }

    // ─────────────────────────────────────────────────────────────────────
    // STATIC API
    // ─────────────────────────────────────────────────────────────────────

    public static void LogEvent(string eventName, string extraData = null)
        => PerformanceLogger.LogEvent(eventName, extraData);
    public static void Flush()        => PerformanceLogger.Flush();
    public static void TakeSnapshot() => PerformanceLogger.TakeSnapshot();

    // ─────────────────────────────────────────────────────────────────────
    // HELPERS
    // ─────────────────────────────────────────────────────────────────────

    private Color   FpsColor(float fps) => fps >= _fpsGood ? TextGreen : fps >= _fpsBad ? TextYellow : TextRed;

    private void SetGray   (TextMeshProUGUI t, string v) { if (t != null) { t.color = TextGray;  SetTMP(t, v); } }
    private void SetColored(TextMeshProUGUI t, string v, Color c) { if (t != null) { t.color = c; SetTMP(t, v); } }
    private void SetTMPSafe(TextMeshProUGUI t, string v) { if (t != null) t.text = v; }

    private string FloatStr(float val, string suffix)
    {
        _sb.Clear(); _sb.Append(val.ToString("F1")); _sb.Append(' '); _sb.Append(suffix);
        return _sb.ToString();
    }

    private static string BytesStr(float bps)
    {
        if (bps >= 1_048_576f) return $"{bps / 1_048_576f:F1} MB";
        if (bps >= 1_024f)     return $"{bps / 1_024f:F1} KB";
        return $"{bps:F0} B";
    }

    private static string CompactInt(int v)
    {
        if (v >= 1_000_000) return $"{v / 1_000_000f:F1}M";
        if (v >= 1_000)     return $"{v / 1_000f:F1}K";
        return v.ToString();
    }

    private static void SetTMP(TextMeshProUGUI tmp, string val)
    { if (tmp.text != val) tmp.text = val; }
}

} // namespace LazyCat.PerformanceSystem
