using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;

/// <summary>
/// Reusable URP Renderer Feature for fullscreen bokeh-style blur.
/// Handles two passes internally:
///   1. BlurPass       — blurs the entire screen using a Poisson disc bokeh kernel
///   2. NoBlurPass     — re-draws the NoBlur layer sharp on top after the blur
///
/// Setup:
///   1. Place FullScreenBlur.shader anywhere in your project Assets.
///   2. Right-click it → Create → Material, name it "FullScreenBlurMat".
///   3. Universal Renderer Data → Add Renderer Feature → FullScreenBlur.
///   4. Assign the material. Create a "NoBlur" layer in Project Settings → Tags and Layers.
///   5. Remove "NoBlur" from the main camera Culling Mask — this feature draws it.
///
/// Usage from any script:
///   FullScreenBlur.SetStrength(10f);          // blur on
///   FullScreenBlur.SetStrength(0f);           // blur off
///   FullScreenBlur.SetHasNoBlurObjects(true); // call when objects enter NoBlur layer
/// </summary>
public class FullScreenBlur : ScriptableRendererFeature
{
    [Tooltip("Material using the Hidden/FullScreenBlur shader.")]
    public Material blurMaterial;

    [Tooltip("Layer name for objects that should appear sharp above the blur.")]
    public string noBlurLayerName = "NoBlur";

    [Tooltip("Number of blur passes. 2 = standard bokeh. 3-4 = heavier.")]
    [Range(1, 4)]
    public int blurPasses = 2;

    public static float Strength         { get; private set; } = 0f;
    public static int   NoBlurLayer      { get; private set; } = -1;
    public static bool  HasNoBlurObjects { get; private set; } = false;

    public static void SetStrength(float v)        => Strength = Mathf.Max(0f, v);
    public static void SetHasNoBlurObjects(bool v) => HasNoBlurObjects = v;

    private static readonly int BlurStrengthId = Shader.PropertyToID("_BlurStrength");

    private BlurPass   _blurPass;
    private NoBlurPass _noBlurPass;

    public override void Create()
    {
        NoBlurLayer = LayerMask.NameToLayer(noBlurLayerName);

#if UNITY_EDITOR
        if (NoBlurLayer == -1)
            Debug.LogWarning($"[FullScreenBlur] Layer '{noBlurLayerName}' not found.");
#endif

        _blurPass = new BlurPass(BlurStrengthId, blurPasses)
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing
        };

        _noBlurPass = new NoBlurPass(NoBlurLayer)
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (renderingData.cameraData.cameraType == CameraType.SceneView) return;
        if (blurMaterial == null) return;

        _blurPass.Setup(blurMaterial);
        renderer.EnqueuePass(_blurPass);

        if (NoBlurLayer != -1)
            renderer.EnqueuePass(_noBlurPass);
    }

    protected override void Dispose(bool disposing) { }

    // ── Pass 1: Bokeh blur using AddBlitPass (correct Unity 6 API) ────────

    private class BlurPass : ScriptableRenderPass
    {
        private Material     _mat;
        private readonly int _strengthId;
        private readonly int _passes;

        public BlurPass(int strengthId, int passes)
        {
            _strengthId = strengthId;
            _passes     = Mathf.Clamp(passes, 1, 4);
        }

        public void Setup(Material mat) => _mat = mat;

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (Strength < 0.01f) return;
            if (_mat == null) return;

            _mat.SetFloat(_strengthId, Strength);

            var resourceData = frameData.Get<UniversalResourceData>();

            // Ping-pong using AddBlitPass — the correct Unity 6 fullscreen blit API.
            // Each pass blits source → temp, then temp → source, stacking the
            // Poisson disc kernel for wider bokeh on higher pass counts.
            for (int i = 0; i < _passes; i++)
            {
                TextureHandle src = resourceData.activeColorTexture;

                // Create a fresh temp texture matching the camera color
                var desc = renderGraph.GetTextureDesc(src);
                desc.name         = $"_BlurTemp_{i}";
                desc.clearBuffer  = false;
                TextureHandle dst = renderGraph.CreateTexture(desc);

                var blitParams = new RenderGraphUtils.BlitMaterialParameters(src, dst, _mat, 0);
                renderGraph.AddBlitPass(blitParams, passName: $"FullScreenBlur_Pass{i}");

                // Redirect camera color to the blurred result so the next pass reads it
                resourceData.cameraColor = dst;
            }
        }

        [System.Obsolete]
        public override void Execute(ScriptableRenderContext ctx, ref RenderingData rd) { }
    }

    // ── Pass 2: Re-draw NoBlur layer sharp on top ─────────────────────────

    private class NoBlurPass : ScriptableRenderPass
    {
        private readonly int _layerMask;

        public NoBlurPass(int layer) => _layerMask = layer == -1 ? 0 : (1 << layer);

        private class Data { public RendererListHandle list; }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_layerMask == 0 || Strength < 0.01f || !HasNoBlurObjects) return;

            var res = frameData.Get<UniversalResourceData>();
            var cam = frameData.Get<UniversalCameraData>();
            var rd  = frameData.Get<UniversalRenderingData>();

            var filter  = new FilteringSettings(RenderQueueRange.all, _layerMask);
            var sorting = new SortingSettings(cam.camera) { criteria = SortingCriteria.CommonOpaque };
            var drawing = new DrawingSettings(new ShaderTagId("UniversalForward"), sorting);
            var lp      = new RendererListParams(rd.cullResults, drawing, filter);

            using (var builder = renderGraph.AddRasterRenderPass<Data>("NoBlurLayer", out var d))
            {
                d.list = renderGraph.CreateRendererList(lp);
                builder.SetRenderAttachment(res.activeColorTexture, 0);
                builder.SetRenderAttachmentDepth(res.activeDepthTexture);
                builder.UseRendererList(d.list);
                builder.SetRenderFunc(static (Data d, RasterGraphContext ctx) =>
                    ctx.cmd.DrawRendererList(d.list));
            }
        }

        [System.Obsolete]
        public override void Execute(ScriptableRenderContext ctx, ref RenderingData rd) { }
    }
}
