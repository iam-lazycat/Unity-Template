using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Unity.Profiling;

// Pipeline usings — only compiled when the matching define is set.
// Add to Project Settings → Player → Scripting Define Symbols:
//   URP          → USING_URP
//   HDRP         → USING_HDRP
//   Built-in PPv2 → USING_PPV2

#if USING_URP
using UnityEngine.Rendering.Universal;
#endif
#if USING_HDRP
using UnityEngine.Rendering.HighDefinition;
#endif
#if USING_PPV2
using UnityEngine.Rendering.PostProcessing;
#endif

namespace LazyCat.PerformanceSystem
{

[AddComponentMenu("Tools/LazyCat/Performance System/Performance Logger")]
public class PerformanceLogger : MonoBehaviour
{
    private enum RenderPipeline { BuiltIn, URP, HDRP, Unknown }

    private static PerformanceLogger _instance;

    // How long to wait before spike detection and stats accumulation kick in.
    // Avoids false positives from the first-frame load hitch.
    private const float WarmupSeconds = 5f;

    // GC alloc must exceed this per-frame to be labelled a GC spike (bytes).
    // 512KB filters out normal small allocations that aren't actually problematic.
    private const long GcSpikeThresholdBytes = 512 * 1024;

    [Header("Logging Intervals")]
    [Tooltip("How often the core stats row is written (seconds).")]
    [SerializeField] private float coreInterval   = 5f;

    [Tooltip("Interval for Physics / Memory / Renderer / Shader / PostFX snapshots (seconds).")]
    [SerializeField] private float detailInterval = 30f;

    [Tooltip("Interval for Lighting, Audio, and Script snapshots (seconds).")]
    [SerializeField] private float heavyInterval  = 60f;

    [Header("Spike & Leak Detection")]
    [Tooltip("FPS below this triggers a SPIKE entry.")]
    [SerializeField] private float spikeThreshold  = 30f;

    [Tooltip("RAM growth in MB over one detailInterval that triggers a LEAK WARNING.")]
    [SerializeField] private float leakThresholdMB = 100f;

    private static string LogPath =>
#if UNITY_EDITOR
        Path.Combine(Application.dataPath, "../Logs/perf_session.log");
#else
        Path.Combine(Application.persistentDataPath, "Logs/perf_session.log");
#endif

    // Async write queue — main thread only enqueues, background thread drains.
    private static readonly ConcurrentQueue<string> _writeQueue = new ConcurrentQueue<string>();
    private static Thread       _writerThread;
    private static bool         _writerRunning;
    private static StreamWriter _writer;

    private ProfilerRecorder _cpuRecorder;
    private ProfilerRecorder _drawCallsRecorder;
    private ProfilerRecorder _trianglesRecorder;
    private ProfilerRecorder _verticesRecorder;
    private ProfilerRecorder _setPassRecorder;
    private ProfilerRecorder _shadowCastersRecorder;
    private ProfilerRecorder _gcAllocRecorder;
    private ProfilerRecorder _gcUsedRecorder;
    private ProfilerRecorder _gcReservedRecorder;

    private readonly FrameTiming[] _frameTimings = new FrameTiming[1];

    private RenderPipeline _pipeline;
    private float _coreTimer;
    private float _detailTimer;
    private float _heavyTimer;
    private bool  _warmedUp;

    // Sampled each frame
    private float _fps;
    private float _frameMs;
    private float _cpuMs;
    private float _gpuMs;
    private float _ramMB;
    private int   _drawCalls;
    private int   _triangles;
    private int   _vertices;
    private int   _setPass;
    private int   _shadowCasters;
    private long  _gcAllocBytes;

    // Spike tracking
    private float _lastFps;
    private float _lastFrameMs;
    private float _lastSpikeTime;
    private int   _spikeCount;
    private bool  _inSpike;

    // Memory tracking
    private float _ramAtDetailStart;
    private float _sessionStartRam;
    private float _sessionStartTime;

    // Session aggregates — only accumulated after warmup to avoid startup skew
    private float _minFps        = float.MaxValue;
    private float _maxFps        = float.MinValue;
    private float _totalFps;
    private int   _fpsSamples;
    private float _peakCpu;
    private float _peakGpu;
    private float _peakRam;
    private float _peakDrawCalls;
    private float _avgCpuSum;
    private float _avgGpuSum;
    private float _avgRamSum;
    private float _avgDrawSum;
    private int   _statSamples;
    private int   _totalCustomEvents;

    private readonly List<string> _warnings       = new List<string>();
    private readonly List<string> _customEventLog = new List<string>();

    // Scene tracking
    private string _currentScene;
    private float  _sceneStartTime;
    private float  _ramAtSceneStart;
    private int    _drawsAtSceneStart;
    private int    _gobsAtSceneStart;

    // -------------------------------------------------------------------------

    private void Awake()
    {
        if (_instance != null && _instance != this) { Destroy(gameObject); return; }
        _instance = this;

        _pipeline = DetectPipeline();
        StartWriterThread();
        SceneManager.sceneLoaded   += OnSceneLoaded;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void OnEnable()
    {
        _cpuRecorder           = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread",          15);
        _drawCallsRecorder     = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Draw Calls Count",     15);
        _trianglesRecorder     = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Triangles Count",      15);
        _verticesRecorder      = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Vertices Count",       15);
        _setPassRecorder       = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "SetPass Calls Count",  15);
        _shadowCastersRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render,   "Shadow Casters Count", 15);
        _gcAllocRecorder       = ProfilerRecorder.StartNew(ProfilerCategory.Memory,   "GC.Alloc",             15);
        _gcUsedRecorder        = ProfilerRecorder.StartNew(ProfilerCategory.Memory,   "GC Used Memory",        1);
        _gcReservedRecorder    = ProfilerRecorder.StartNew(ProfilerCategory.Memory,   "GC Reserved Memory",    1);
    }

    private void OnDisable()
    {
        _cpuRecorder.Dispose();
        _drawCallsRecorder.Dispose();
        _trianglesRecorder.Dispose();
        _verticesRecorder.Dispose();
        _setPassRecorder.Dispose();
        _shadowCastersRecorder.Dispose();
        _gcAllocRecorder.Dispose();
        _gcUsedRecorder.Dispose();
        _gcReservedRecorder.Dispose();
    }

    private void Start()
    {
        _sessionStartTime = Time.realtimeSinceStartup;
        _sessionStartRam  = Profiler.GetTotalAllocatedMemoryLong() / 1_048_576f;
        _ramAtDetailStart = _sessionStartRam;
        _currentScene     = SceneManager.GetActiveScene().name;
        _sceneStartTime   = _sessionStartTime;
        _ramAtSceneStart  = _sessionStartRam;

        WriteSessionHeader();
        WritePostFxSnapshot();
    }

    private void Update()
    {
        SampleStats();

        // Warmup — use realtimeSinceStartup so a single huge first-frame hitch
        // (e.g. a 6s load spike) can't jump past the threshold and immediately
        // capture a 0 FPS frame on the same Update call.
        if (!_warmedUp)
        {
            if (Time.realtimeSinceStartup - _sessionStartTime < WarmupSeconds) return;

            _warmedUp = true;

            // Reset timers so first rows fire one full interval after warmup, not instantly.
            _coreTimer   = 0f;
            _detailTimer = 0f;
            _heavyTimer  = 0f;

            // Reset peaks/min/max so startup cost never appears in the summary.
            _peakCpu       = 0f;
            _peakGpu       = 0f;
            _peakRam       = 0f;
            _peakDrawCalls = 0f;
            _minFps        = float.MaxValue;
            _maxFps        = float.MinValue;

            // Skip this exact frame — _lastFps is still the warmup value.
            // Let one clean frame pass before CheckSpike compares anything.
            _lastFps     = _fps;
            _lastFrameMs = _frameMs;
            return;
        }

        CheckSpike();

        _coreTimer   += Time.unscaledDeltaTime;
        _detailTimer += Time.unscaledDeltaTime;
        _heavyTimer  += Time.unscaledDeltaTime;

        if (_coreTimer >= coreInterval)
        {
            _coreTimer = 0f;
            WriteCoreRow();
            AccumulateSessionStats();
        }

        if (_detailTimer >= detailInterval)
        {
            _detailTimer = 0f;
            WritePhysicsSnapshot();
            WriteMemorySnapshot();
            WriteRendererSnapshot();
            WriteShaderSnapshot();
            WritePostFxSnapshot();
            CheckMemoryLeak();
        }

        if (_heavyTimer >= heavyInterval)
        {
            _heavyTimer = 0f;
            WriteLightingSnapshot();
            WriteAudioSnapshot();
            WriteScriptSnapshot();
        }

        _lastFps     = _fps;
        _lastFrameMs = _frameMs;
    }

    private void OnApplicationQuit()
    {
        WriteSessionSummary();
        StopWriterThread();
        SceneManager.sceneLoaded   -= OnSceneLoaded;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    // -------------------------------------------------------------------------
    // Public API

    public static void LogEvent(string eventName, string extraData = null)
    {
        if (_instance == null) return;
        _instance._totalCustomEvents++;

        string ts    = Timestamp();
        string extra = extraData != null ? $" | {extraData}" : "";
        _instance._customEventLog.Add($"  [{ts}] {eventName}{extra}");
        Enqueue($"[EVENT][{ts}] {eventName}{extra} | FPS:{_instance._fps:F0} CPU:{_instance._cpuMs:F1}ms GPU:{_instance._gpuMs:F1}ms RAM:{_instance._ramMB:F0}MB Draws:{_instance._drawCalls}");
    }

    public static void Flush() => _writer?.Flush();

    public static void TakeSnapshot()
    {
        if (_instance == null) return;
        _instance.WriteCoreRow();
        _instance.WritePhysicsSnapshot();
        _instance.WriteMemorySnapshot();
        _instance.WriteRendererSnapshot();
        _instance.WriteShaderSnapshot();
        _instance.WritePostFxSnapshot();
        _instance.WriteLightingSnapshot();
        _instance.WriteAudioSnapshot();
    }

    // -------------------------------------------------------------------------
    // Pipeline detection

    private static RenderPipeline DetectPipeline()
    {
        var asset = GraphicsSettings.currentRenderPipeline;
        if (asset == null) return RenderPipeline.BuiltIn;
        string t = asset.GetType().FullName ?? "";
        if (t.Contains("UniversalRenderPipelineAsset")) return RenderPipeline.URP;
        if (t.Contains("HDRenderPipelineAsset"))        return RenderPipeline.HDRP;
        return RenderPipeline.Unknown;
    }

    private static string PipelineName(RenderPipeline p) => p switch
    {
        RenderPipeline.URP     => "URP",
        RenderPipeline.HDRP    => "HDRP",
        RenderPipeline.BuiltIn => "Built-in",
        _                      => "Unknown SRP"
    };

    // -------------------------------------------------------------------------
    // Scene events

    private void OnSceneUnloaded(Scene scene)
    {
        float ramNow  = Profiler.GetTotalAllocatedMemoryLong() / 1_048_576f;
        int   gobsNow = FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length;
        string ts     = Timestamp();

        Enqueue($"[SCENE CHANGE][{ts}]");
        Enqueue($"  Unloaded: {scene.name} | Time in scene: {FormatDuration(Time.realtimeSinceStartup - _sceneStartTime)}");
        Enqueue($"  RAM before: {_ramAtSceneStart:F0}MB | After: {ramNow:F0}MB | Delta: {ramNow - _ramAtSceneStart:+0.#;-0.#;0}MB");
        Enqueue($"  Draw Calls before: {_drawsAtSceneStart} | GameObjects before: {_gobsAtSceneStart} | After: {gobsNow} | Delta: {gobsNow - _gobsAtSceneStart:+0;-0;0}");
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        _currentScene      = scene.name;
        _sceneStartTime    = Time.realtimeSinceStartup;
        _ramAtSceneStart   = Profiler.GetTotalAllocatedMemoryLong() / 1_048_576f;
        _drawsAtSceneStart = _drawCalls;
        _gobsAtSceneStart  = FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length;
        WritePostFxSnapshot();
    }

    // -------------------------------------------------------------------------
    // Sampling

    private void SampleStats()
    {
        float dt  = Time.unscaledDeltaTime;
        _fps      = dt > 0f ? 1f / dt : 0f;
        _frameMs  = dt * 1000f;
        _cpuMs    = _cpuRecorder.Valid ? _cpuRecorder.LastValue / 1_000_000f : 0f;

        FrameTimingManager.CaptureFrameTimings();
        uint captured = FrameTimingManager.GetLatestTimings(1, _frameTimings);
        _gpuMs = captured > 0 ? (float)_frameTimings[0].gpuFrameTime : 0f;

        _ramMB         = Profiler.GetTotalAllocatedMemoryLong() / 1_048_576f;
        _drawCalls     = _drawCallsRecorder.Valid     ? (int)_drawCallsRecorder.LastValue     : 0;
        _triangles     = _trianglesRecorder.Valid     ? (int)_trianglesRecorder.LastValue     : 0;
        _vertices      = _verticesRecorder.Valid      ? (int)_verticesRecorder.LastValue      : 0;
        _setPass       = _setPassRecorder.Valid       ? (int)_setPassRecorder.LastValue       : 0;
        _shadowCasters = _shadowCastersRecorder.Valid ? (int)_shadowCastersRecorder.LastValue : 0;
        _gcAllocBytes  = _gcAllocRecorder.Valid       ? _gcAllocRecorder.LastValue            : 0;

        // Only track peaks after warmup so first-frame cost doesn't skew results
        if (!_warmedUp) return;
        if (_ramMB     > _peakRam)       _peakRam       = _ramMB;
        if (_cpuMs     > _peakCpu)       _peakCpu       = _cpuMs;
        if (_gpuMs     > _peakGpu)       _peakGpu       = _gpuMs;
        if (_drawCalls > _peakDrawCalls) _peakDrawCalls = _drawCalls;
    }

    private void AccumulateSessionStats()
    {
        if (!_warmedUp || _fps <= 0f) return;

        _totalFps += _fps;
        _fpsSamples++;
        if (_fps < _minFps) _minFps = _fps;
        if (_fps > _maxFps) _maxFps = _fps;

        _avgCpuSum  += _cpuMs;
        _avgGpuSum  += _gpuMs;
        _avgRamSum  += _ramMB;
        _avgDrawSum += _drawCalls;
        _statSamples++;
    }

    // -------------------------------------------------------------------------
    // Spike detection

    private void CheckSpike()
    {
        // Only fire if fps is actually valid and we've warmed up
        bool isSpike = _warmedUp && _fps > 0f && _fps < spikeThreshold;

        if (isSpike && !_inSpike)
        {
            _inSpike = true;
            _spikeCount++;

            float timeSinceLast = _lastSpikeTime > 0f ? Time.realtimeSinceStartup - _lastSpikeTime : -1f;
            _lastSpikeTime = Time.realtimeSinceStartup;

            // Only label as GC spike if the allocation is actually large
            string gcNote = _gcAllocBytes >= GcSpikeThresholdBytes
                ? $" ← GC spike ({_gcAllocBytes / 1024f:F0}KB this frame)"
                : "";

            string ts = Timestamp();
            Enqueue($"[SPIKE][{ts}]");
            Enqueue($"  FPS: {_lastFps:F0} → {_fps:F0} | Frame: {_frameMs:F1}ms (was {_lastFrameMs:F1}ms)");
            Enqueue($"  CPU: {_cpuMs:F1}ms | GPU: {_gpuMs:F1}ms | RAM: {_ramMB:F0}MB{gcNote}");
            Enqueue($"  Draws: {_drawCalls} | Tris: {TrisStr(_triangles)} | SetPass: {_setPass} | ShadowCasters: {_shadowCasters}");
            if (timeSinceLast >= 0f)
                Enqueue($"  Time since last spike: {timeSinceLast:F1}s | Total this session: {_spikeCount}");
            else
                Enqueue($"  Total this session: {_spikeCount}");
        }
        else if (!isSpike)
        {
            _inSpike = false;
        }
    }

    // -------------------------------------------------------------------------
    // Memory leak check

    private void CheckMemoryLeak()
    {
        float growth      = _ramMB - _ramAtDetailStart;
        _ramAtDetailStart = _ramMB;

        if (growth < leakThresholdMB) return;

        string ts = Timestamp();
        Enqueue($"[LEAK WARNING][{ts}]");
        Enqueue($"  RAM grew {growth:F0}MB over last {detailInterval:F0}s ({growth / detailInterval:F1}MB/s)");
        Enqueue($"  Current: {_ramMB:F0}MB | Session start: {_sessionStartRam:F0}MB | Total growth: +{_ramMB - _sessionStartRam:F0}MB");
        Enqueue($"  Check for: uncleaned event listeners, missing Dispose(), pooling issues");
        AddWarning("RAM growth detected — possible memory leak");
    }

    // -------------------------------------------------------------------------
    // Core stats row

    private void WriteCoreRow()
    {
        string ts = Timestamp();
        Enqueue($"[{ts}] FPS:{_fps:F0} | Frame:{_frameMs:F1}ms | CPU:{_cpuMs:F1}ms | GPU:{(_gpuMs > 0f ? _gpuMs.ToString("F1") + "ms" : "N/A")} | RAM:{_ramMB:F0}MB | Draws:{_drawCalls} | Tris:{TrisStr(_triangles)} | Verts:{TrisStr(_vertices)} | SetPass:{_setPass} | ShadowCasters:{_shadowCasters} | Scene:{_currentScene}");
    }

    // -------------------------------------------------------------------------
    // Physics snapshot

    private void WritePhysicsSnapshot()
    {
        var rbs      = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
        int sleeping = 0, kinematic = 0;
        foreach (var rb in rbs)
        {
            if (rb.IsSleeping()) sleeping++;
            if (rb.isKinematic)  kinematic++;
        }

        string ts = Timestamp();
        Enqueue($"[PHYSICS][{ts}]");
        Enqueue($"  Rigidbodies: {rbs.Length} | Sleeping: {sleeping} | Kinematic: {kinematic}");
        Enqueue($"  Colliders: {FindObjectsByType<Collider>(FindObjectsSortMode.None).Length}");
        Enqueue($"  FixedUpdate: {1f / Time.fixedDeltaTime:F0}hz ({Time.fixedDeltaTime:F4}s) | Gravity: {Physics.gravity} | Solver iterations: {Physics.defaultSolverIterations}");
    }

    // -------------------------------------------------------------------------
    // Memory snapshot

    private void WriteMemorySnapshot()
    {
        long totalAlloc   = Profiler.GetTotalAllocatedMemoryLong();
        long totalReserve = Profiler.GetTotalReservedMemoryLong();
        long gcHeap       = _gcReservedRecorder.Valid ? _gcReservedRecorder.LastValue : 0;
        long gcUsed       = _gcUsedRecorder.Valid     ? _gcUsedRecorder.LastValue     : 0;
        long texMem       = Profiler.GetAllocatedMemoryForGraphicsDriver();

        string gcNote = _gcAllocBytes == 0 ? "0B ← ideal"
                      : _gcAllocBytes >= GcSpikeThresholdBytes ? $"{_gcAllocBytes / 1024f:F0}KB ← high"
                      : $"{_gcAllocBytes / 1024f:F1}KB";

        string ts = Timestamp();
        Enqueue($"[MEMORY][{ts}]");
        Enqueue($"  Allocated: {totalAlloc / 1_048_576f:F0}MB | Reserved: {totalReserve / 1_048_576f:F0}MB");
        Enqueue($"  GC Heap: {gcHeap / 1_048_576f:F0}MB | GC Used: {gcUsed / 1_048_576f:F0}MB");
        Enqueue($"  GPU Driver (textures): {texMem / 1_048_576f:F0}MB");
        Enqueue($"  Assets: {Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Length} | GameObjects: {FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length}");
        Enqueue($"  GC Alloc this frame: {gcNote}");
        Enqueue($"  GC Collections (Gen0/1/2): {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
    }

    // -------------------------------------------------------------------------
    // Renderer snapshot

    private void WriteRendererSnapshot()
    {
        bool srpBatcher  = GraphicsSettings.useScriptableRenderPipelineBatching;
        string batchNote = (_setPass == 0 && _drawCalls > 0) ? " ← nothing is batching" : "";

        string ts = Timestamp();
        Enqueue($"[RENDERER][{ts}] Pipeline: {PipelineName(_pipeline)}");
        Enqueue($"  Draws: {_drawCalls} | SetPass: {_setPass}{batchNote} | ShadowCasters: {_shadowCasters}{(_shadowCasters > 100 ? " ← HIGH" : "")}");
        Enqueue($"  Tris: {TrisStr(_triangles)} | Verts: {TrisStr(_vertices)}");
        Enqueue($"  Skinned Meshes: {FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None).Length} | Animators playing: {CountPlayingAnimators()} | Particle Systems: {FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Length}");
        if (_pipeline != RenderPipeline.BuiltIn)
            Enqueue($"  SRP Batcher: {(srpBatcher ? "Enabled" : "Disabled ← consider enabling")}");

        if (_setPass == 0 && _drawCalls > 0) AddWarning("SetPass calls are 0 — nothing is batching");
        if (_shadowCasters > 100)            AddWarning($"Shadow casters: {_shadowCasters} — high for scene complexity");
    }

    private int CountPlayingAnimators()
    {
        int c = 0;
        foreach (var a in FindObjectsByType<Animator>(FindObjectsSortMode.None))
            if (a.isActiveAndEnabled && a.runtimeAnimatorController != null) c++;
        return c;
    }

    // -------------------------------------------------------------------------
    // Shader snapshot

    private void WriteShaderSnapshot()
    {
        var shaderCounts = new Dictionary<string, int>();
        int totalMats    = 0;
        bool hasCustom   = false;

        foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            foreach (var mat in r.sharedMaterials)
            {
                if (mat == null || mat.shader == null) continue;
                totalMats++;
                string sn = mat.shader.name;
                shaderCounts.TryAdd(sn, 0);
                shaderCounts[sn]++;
                if (!IsBuiltinShader(sn)) hasCustom = true;
            }
        }

        string ts = Timestamp();
        Enqueue($"[SHADERS][{ts}]");
        Enqueue($"  Materials: {totalMats} | Unique shaders: {shaderCounts.Count}");
        foreach (var kv in shaderCounts)
            Enqueue($"    {kv.Key}: {kv.Value}{(!IsBuiltinShader(kv.Key) ? " ← custom" : "")}");

        if (hasCustom) AddWarning("Custom shaders detected — verify SRP Batcher compatibility");
    }

    private static bool IsBuiltinShader(string name) =>
        name.StartsWith("Universal Render Pipeline") ||
        name.StartsWith("HDRP/")                    ||
        name.StartsWith("High Definition Render Pipeline") ||
        name.StartsWith("Hidden/")                  ||
        name.StartsWith("Standard")                 ||
        name.StartsWith("Skybox/")                  ||
        name.StartsWith("Particles/")               ||
        name.StartsWith("Sprites/")                 ||
        name.StartsWith("Unlit/")                   ||
        name.StartsWith("UI/")                      ||
        name.StartsWith("Legacy Shaders/");

    // -------------------------------------------------------------------------
    // PostFX snapshot — branches per pipeline

    private void WritePostFxSnapshot()
    {
        string ts = Timestamp();
        Enqueue($"[POSTFX][{ts}] Pipeline: {PipelineName(_pipeline)}");

        switch (_pipeline)
        {
            case RenderPipeline.URP:     WritePostFx_URP();     break;
            case RenderPipeline.HDRP:    WritePostFx_HDRP();    break;
            case RenderPipeline.BuiltIn: WritePostFx_BuiltIn(); break;
            default: Enqueue("  Unknown pipeline — cannot read PostFX"); break;
        }
    }

    private void WritePostFx_URP()
    {
#if USING_URP
        var volume = FindFirstObjectByType<Volume>();
        if (volume == null || volume.profile == null) { Enqueue("  No global Volume found"); return; }

        var profile = volume.profile;
        int active  = 0;

        LogUrpFx<Bloom>(profile, "Bloom", ref active, c =>
            $"Intensity:{c.intensity.value:F2} Threshold:{c.threshold.value:F2}");
        LogUrpFx<ScreenSpaceAmbientOcclusion>(profile, "SSAO", ref active, _ => "← expensive");
        LogUrpFx<ColorAdjustments>(profile, "Color Grading", ref active, _ => "");
        LogUrpFx<Tonemapping>(profile, "Tonemapping", ref active, c => $"Mode:{c.mode.value}");
        LogUrpFx<DepthOfField>(profile, "Depth of Field", ref active, c => $"Mode:{c.mode.value}");
        LogUrpFx<MotionBlur>(profile, "Motion Blur", ref active, c => $"Quality:{c.quality.value}");
        LogUrpFx<Vignette>(profile, "Vignette", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogUrpFx<ChromaticAberration>(profile, "Chromatic Aberration", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogUrpFx<FilmGrain>(profile, "Film Grain", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogUrpFx<LensDistortion>(profile, "Lens Distortion", ref active, _ => "");
        LogUrpFx<PaniniProjection>(profile, "Panini Projection", ref active, _ => "");
        LogUrpFx<WhiteBalance>(profile, "White Balance", ref active, _ => "");
        LogUrpFx<SplitToning>(profile, "Split Toning", ref active, _ => "");

        string cost = active >= 5 ? "HIGH" : active >= 3 ? "MEDIUM" : active >= 1 ? "LOW" : "NONE";
        Enqueue($"  Active: {active} | Estimated GPU cost: {cost}");

        if (active >= 5) AddWarning($"High PostFX load — {active} effects active");
#else
        Enqueue("  Add USING_URP to Scripting Define Symbols to enable PostFX reading.");
#endif
    }

#if USING_URP
    private void LogUrpFx<T>(VolumeProfile profile, string label, ref int count, Func<T, string> detail)
        where T : VolumeComponent
    {
        if (profile.TryGet<T>(out var c) && c.active && c.IsActive())
        {
            string d = detail(c);
            Enqueue($"  {label}: ON{(d.Length > 0 ? " | " + d : "")}");
            count++;
        }
        else Enqueue($"  {label}: OFF");
    }
#endif

    private void WritePostFx_HDRP()
    {
#if USING_HDRP
        var volume = FindFirstObjectByType<Volume>();
        if (volume == null || volume.profile == null) { Enqueue("  No global Volume found"); return; }

        var profile = volume.profile;
        int active  = 0;

        LogHdrpFx<Bloom>(profile, "Bloom", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogHdrpFx<AmbientOcclusion>(profile, "Ambient Occlusion", ref active, c => $"Intensity:{c.intensity.value:F2} ← expensive");
        LogHdrpFx<ScreenSpaceReflection>(profile, "SSR", ref active, _ => "← expensive");
        LogHdrpFx<GlobalIllumination>(profile, "SSGI", ref active, _ => "← very expensive");
        LogHdrpFx<ColorAdjustments>(profile, "Color Adjustments", ref active, _ => "");
        LogHdrpFx<Tonemapping>(profile, "Tonemapping", ref active, c => $"Mode:{c.mode.value}");
        LogHdrpFx<DepthOfField>(profile, "Depth of Field", ref active, c => $"Mode:{c.focusMode.value}");
        LogHdrpFx<MotionBlur>(profile, "Motion Blur", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogHdrpFx<Vignette>(profile, "Vignette", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogHdrpFx<ChromaticAberration>(profile, "Chromatic Aberration", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogHdrpFx<FilmGrain>(profile, "Film Grain", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogHdrpFx<Exposure>(profile, "Exposure", ref active, c => $"Mode:{c.mode.value}");
        LogHdrpFx<ContactShadows>(profile, "Contact Shadows", ref active, _ => "← expensive");
        LogHdrpFx<VolumetricClouds>(profile, "Volumetric Clouds", ref active, _ => "← very expensive");
        LogHdrpFx<Fog>(profile, "Fog", ref active, _ => "");

        string cost = active >= 6 ? "HIGH" : active >= 3 ? "MEDIUM" : active >= 1 ? "LOW" : "NONE";
        Enqueue($"  Active: {active} | Estimated GPU cost: {cost}");
#else
        Enqueue("  Add USING_HDRP to Scripting Define Symbols to enable PostFX reading.");
#endif
    }

#if USING_HDRP
    private void LogHdrpFx<T>(VolumeProfile profile, string label, ref int count, Func<T, string> detail)
        where T : VolumeComponent
    {
        if (profile.TryGet<T>(out var c) && c.active && c.IsActive())
        {
            string d = detail(c);
            Enqueue($"  {label}: ON{(d.Length > 0 ? " | " + d : "")}");
            count++;
        }
        else Enqueue($"  {label}: OFF");
    }
#endif

    private void WritePostFx_BuiltIn()
    {
#if USING_PPV2
        var ppv = FindFirstObjectByType<PostProcessVolume>();
        if (ppv == null || ppv.profile == null) { Enqueue("  No PostProcessVolume found"); return; }

        var profile = ppv.profile;
        int active  = 0;

        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.Bloom>(profile, "Bloom", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.AmbientOcclusion>(profile, "Ambient Occlusion", ref active, c => $"Intensity:{c.intensity.value:F2} ← expensive");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.ColorGrading>(profile, "Color Grading", ref active, c => $"Mode:{c.gradingMode.value}");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.Vignette>(profile, "Vignette", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.DepthOfField>(profile, "Depth of Field", ref active, _ => "");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.MotionBlur>(profile, "Motion Blur", ref active, c => $"ShutterAngle:{c.shutterAngle.value:F0}°");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.ChromaticAberration>(profile, "Chromatic Aberration", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.Grain>(profile, "Grain", ref active, c => $"Intensity:{c.intensity.value:F2}");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.ScreenSpaceReflections>(profile, "SSR", ref active, _ => "← expensive");
        LogPPv2Fx<UnityEngine.Rendering.PostProcessing.AutoExposure>(profile, "Auto Exposure", ref active, _ => "");

        string cost = active >= 5 ? "HIGH" : active >= 3 ? "MEDIUM" : active >= 1 ? "LOW" : "NONE";
        Enqueue($"  Active: {active} | Estimated GPU cost: {cost}");
#else
        Enqueue("  Built-in pipeline with no PPv2. Add USING_PPV2 if you use PostProcessing Stack v2.");
#endif
    }

#if USING_PPV2
    private void LogPPv2Fx<T>(PostProcessProfile profile, string label, ref int count, Func<T, string> detail)
        where T : PostProcessEffectSettings
    {
        if (profile.TryGetSettings<T>(out var s) && s.enabled.value && s.active)
        {
            string d = detail(s);
            Enqueue($"  {label}: ON{(d.Length > 0 ? " | " + d : "")}");
            count++;
        }
        else Enqueue($"  {label}: OFF");
    }
#endif

    // -------------------------------------------------------------------------
    // Lighting snapshot

    private void WriteLightingSnapshot()
    {
        var lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        int dir = 0, point = 0, spot = 0, area = 0;
        int realtime = 0, baked = 0, mixed = 0;

        foreach (var l in lights)
        {
            switch (l.type)
            {
                case LightType.Directional: dir++;   break;
                case LightType.Point:       point++; break;
                case LightType.Spot:        spot++;  break;
                case LightType.Rectangle:        area++;  break;
            }
            switch (l.bakingOutput.lightmapBakeType)
            {
                case LightmapBakeType.Realtime: realtime++; break;
                case LightmapBakeType.Baked:    baked++;    break;
                case LightmapBakeType.Mixed:    mixed++;    break;
            }
        }

        string ts = Timestamp();
        Enqueue($"[LIGHTING][{ts}]");
        Enqueue($"  Lights: {lights.Length} | Dir:{dir} Point:{point} Spot:{spot} Area:{area}");
        Enqueue($"  Realtime:{realtime} | Baked:{baked} | Mixed:{mixed}");
        Enqueue($"  Light Probe Groups: {FindObjectsByType<LightProbeGroup>(FindObjectsSortMode.None).Length} | Reflection Probes: {FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None).Length}");
        Enqueue($"  Ambient: {RenderSettings.ambientMode} | Fog: {(RenderSettings.fog ? $"ON Mode:{RenderSettings.fogMode}" : "OFF")}");
        Enqueue($"  Shadows: Dist:{QualitySettings.shadowDistance}m Cascades:{QualitySettings.shadowCascades} Quality:{QualitySettings.shadows}");

        if (realtime > 3) AddWarning($"High realtime light count ({realtime}) — consider baking some");
    }

    // -------------------------------------------------------------------------
    // Audio snapshot

    private void WriteAudioSnapshot()
    {
        var sources = FindObjectsByType<AudioSource>(FindObjectsSortMode.None);
        int playing = 0;
        foreach (var s in sources) if (s.isPlaying) playing++;

        var cfg   = AudioSettings.GetConfiguration();
        string ts = Timestamp();
        Enqueue($"[AUDIO][{ts}]");
        Enqueue($"  Sources: {sources.Length} | Playing: {playing} | Listeners: {FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Length}");
        Enqueue($"  Sample Rate: {cfg.sampleRate}hz | Buffer: {cfg.dspBufferSize} | Mode: {cfg.speakerMode} | Virtual Voices: {cfg.numVirtualVoices}");
    }

    // -------------------------------------------------------------------------
    // Script snapshot

    private void WriteScriptSnapshot()
    {
        string ts = Timestamp();
        Enqueue($"[SCRIPTS][{ts}]");
        Enqueue($"  MonoBehaviours: {FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).Length} | Animators: {FindObjectsByType<Animator>(FindObjectsSortMode.None).Length}");
        Enqueue($"  Input System (PlayerInput): {(FindFirstObjectByType<UnityEngine.InputSystem.PlayerInput>() != null ? "Active" : "Not found")}");
    }

    // -------------------------------------------------------------------------
    // Session header

    private void WriteSessionHeader()
    {
        string dt     = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        var    rp     = GraphicsSettings.currentRenderPipeline;
        string rpName = rp != null ? rp.name : "Built-in";

        Enqueue($"=== PERFORMANCE SESSION {dt} ===");
        Enqueue($"OS:       {SystemInfo.operatingSystem}");
        Enqueue($"CPU:      {SystemInfo.processorType} | Cores: {SystemInfo.processorCount}");
        Enqueue($"GPU:      {SystemInfo.graphicsDeviceName} | VRAM: {SystemInfo.graphicsMemorySize}MB");
        Enqueue($"RAM:      {SystemInfo.systemMemorySize}MB system | Unity alloc at start: {_sessionStartRam:F0}MB");
        Enqueue($"Unity:    {Application.unityVersion} | GFX API: {SystemInfo.graphicsDeviceType}");
        Enqueue($"Pipeline: {PipelineName(_pipeline)} | Asset: {rpName}");
        Enqueue($"Resolution: {Screen.width}x{Screen.height} | Fullscreen: {Screen.fullScreen}");
        Enqueue($"Quality:  {QualitySettings.names[QualitySettings.GetQualityLevel()]} (Level {QualitySettings.GetQualityLevel()})");
        Enqueue($"VSync:    {(QualitySettings.vSyncCount == 0 ? "Off" : $"On ({QualitySettings.vSyncCount})")} | Target FPS: {Application.targetFrameRate}");
        Enqueue($"Shadows:  Dist:{QualitySettings.shadowDistance}m Cascades:{QualitySettings.shadowCascades} Quality:{QualitySettings.shadows}");
        Enqueue($"MSAA:     {QualitySettings.antiAliasing}x | LOD Bias: {QualitySettings.lodBias:F2}");
        Enqueue($"Scene:    {SceneManager.GetActiveScene().name} | Platform: {Application.platform}");
#if UNITY_EDITOR
        Enqueue("Build:    Editor");
#elif DEVELOPMENT_BUILD
        Enqueue("Build:    Development");
#else
        Enqueue("Build:    Release");
#endif
        Enqueue($"Log:      {LogPath}");
        Enqueue(new string('=', 48));
    }

    // -------------------------------------------------------------------------
    // Session summary

    private void WriteSessionSummary()
    {
        float avgFps  = _fpsSamples  > 0 ? _totalFps  / _fpsSamples  : 0f;
        float avgCpu  = _statSamples > 0 ? _avgCpuSum / _statSamples : 0f;
        float avgGpu  = _statSamples > 0 ? _avgGpuSum / _statSamples : 0f;
        float avgRam  = _statSamples > 0 ? _avgRamSum / _statSamples : 0f;
        float avgDraw = _statSamples > 0 ? _avgDrawSum / _statSamples : 0f;

        Enqueue("");
        Enqueue("=== SESSION SUMMARY ===");
        Enqueue($"Pipeline: {PipelineName(_pipeline)} | Session time: {FormatDuration(Time.realtimeSinceStartup - _sessionStartTime)}");
        Enqueue($"FPS:      Avg:{avgFps:F0} Min:{(_minFps < float.MaxValue ? _minFps.ToString("F0") : "N/A")} Max:{(_maxFps > float.MinValue ? _maxFps.ToString("F0") : "N/A")}");
        Enqueue($"CPU:      Avg:{avgCpu:F1}ms Peak:{_peakCpu:F1}ms");
        Enqueue($"GPU:      Avg:{avgGpu:F1}ms Peak:{_peakGpu:F1}ms");
        Enqueue($"RAM:      Avg:{avgRam:F0}MB Peak:{_peakRam:F0}MB");
        Enqueue($"Draws:    Avg:{avgDraw:F0} Peak:{_peakDrawCalls:F0}");
        Enqueue($"GC Collections (Gen0/1/2): {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
        Enqueue($"Spikes (below {spikeThreshold:F0}fps): {_spikeCount} | Custom Events: {_totalCustomEvents}");
        Enqueue("");
        Enqueue("WARNINGS:");
        if (_warnings.Count == 0)
            Enqueue("  ✓ Clean session — no warnings");
        else
            foreach (var w in _warnings)
                Enqueue($"  ⚠ {w}");

        if (_customEventLog.Count > 0)
        {
            Enqueue("");
            Enqueue("Custom Events:");
            foreach (var e in _customEventLog)
                Enqueue(e);
        }
        Enqueue("======================");
    }

    // -------------------------------------------------------------------------
    // Warning deduplication

    private void AddWarning(string w)
    {
        if (!_warnings.Contains(w)) _warnings.Add(w);
    }

    // -------------------------------------------------------------------------
    // Async writer

    private static void Enqueue(string line) => _writeQueue.Enqueue(line);

    private static void StartWriterThread()
    {
        try
        {
            string dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            _writer = new StreamWriter(LogPath, false, Encoding.UTF8) { AutoFlush = false };
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[PerformanceLogger] Could not open log file: {ex.Message}");
            return;
        }

        _writerRunning = true;
        _writerThread  = new Thread(WriterLoop) { IsBackground = true, Name = "PerfLogger" };
        _writerThread.Start();
    }

    private static void StopWriterThread()
    {
        _writerRunning = false;
        _writerThread?.Join(2000);
        while (_writeQueue.TryDequeue(out string line))
            try { _writer?.WriteLine(line); } catch { }
        _writer?.Flush();
        _writer?.Dispose();
        _writer = null;
    }

    private static void WriterLoop()
    {
        while (_writerRunning || !_writeQueue.IsEmpty)
        {
            while (_writeQueue.TryDequeue(out string line))
                try { _writer?.WriteLine(line); } catch { }
            try { _writer?.Flush(); } catch { }
            if (_writerRunning) Thread.Sleep(500);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers

    private static string Timestamp()
    {
        float t = Time.realtimeSinceStartup;
        return $"{(int)(t / 3600):D2}:{(int)((t % 3600) / 60):D2}:{(int)(t % 60):D2}";
    }

    private static string FormatDuration(float s)
    {
        int m = (int)(s / 60);
        return m > 0 ? $"{m}m {(int)(s % 60):D2}s" : $"{(int)s}s";
    }

    private static string TrisStr(int t)
    {
        if (t >= 1_000_000) return $"{t / 1_000_000f:F1}M";
        if (t >= 1_000)     return $"{t / 1_000f:F1}K";
        return t.ToString();
    }
}

} // namespace LazyCat.PerformanceSystem
