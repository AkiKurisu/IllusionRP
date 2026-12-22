#if ENABLE_UPSCALER_FRAMEWORK
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using global::UnityRhi;
using RgTextureDesc = UnityEngine.Rendering.RenderGraphModule.TextureDesc;

namespace Illusion.Rendering.UnityRHI
{
    public sealed class UnityRHIDLSSUpscaler : AbstractUpscaler, IDisposable
    {
        public const string UpscalerName = "NVIDIA DLSS";

        private static readonly int InputColorId = UnityEngine.Shader.PropertyToID("_DlssInputColor");
        private static readonly int InputDepthId = UnityEngine.Shader.PropertyToID("_DlssInputDepth");
        private static readonly int InputMotionId = UnityEngine.Shader.PropertyToID("_DlssInputMotion");
        private static readonly int EyeSliceId = UnityEngine.Shader.PropertyToID("_DlssEyeSlice");
        private static readonly int CopySourceId = UnityEngine.Shader.PropertyToID("_DlssCopySource");
        private const string ColorArrayKeyword = "_DLSS_COLOR_ARRAY";
        private const string DepthArrayKeyword = "_DLSS_DEPTH_ARRAY";
        private const string MotionArrayKeyword = "_DLSS_MOTION_ARRAY";
        private static readonly ProfilingSampler DispatchSampler = new("IllusionRP DLSS");

        private readonly DLSSUpscalerOptions _options;
        private readonly Dictionary<long, DLSSCameraContext> _contexts = new();
        private readonly List<long> _deadContextKeys = new();
        private readonly MaterialPropertyBlock _prepareProperties = new();
        private readonly MaterialPropertyBlock _copyProperties = new();
        private static UnityRHIDLSSUpscaler _live;
        private Material _prepareMaterial;
        private Material _copyMaterial;
        private Vector2Int _inputResolution = new(1, 1);
        private Vector2Int _outputResolution = new(1, 1);
        private Vector2 _jitter;
        private UpscalerMode _modeHistory;
        private DlssPreset _presetHistory;
        private bool _ready;
        private bool _hasDispatched;
        private bool _warnedFailure;
        private bool _loggedXr;
        private bool _disposed;

        private sealed class PreparePassData
        {
            public TextureHandle Color;
            public TextureHandle Depth;
            public TextureHandle Motion;
            public Material Material;
            public MaterialPropertyBlock Properties;
            public bool ColorArray;
            public bool DepthArray;
            public bool MotionArray;
            public float EyeSlice;
        }

        private sealed class DispatchPassData
        {
            public UnityRHIDLSSUpscaler Upscaler;
            public DLSSCameraContext Context;
            public DLSSCameraContext.DispatchParameters Parameters;
        }

        private sealed class CopyPassData
        {
            public TextureHandle Source;
            public Material Material;
            public MaterialPropertyBlock Properties;
        }

        public UnityRHIDLSSUpscaler(DLSSUpscalerOptions options)
        {
            _options = options != null
                ? options
                : ScriptableObject.CreateInstance<DLSSUpscalerOptions>();
            if (string.IsNullOrEmpty(_options.UpscalerName))
                _options.UpscalerName = UpscalerName;

#if !UNITY_EDITOR || UNITY_EDITOR_WIN
            _ready = RhiCore.IsD3D12Active && RhiCore.IsNgxDlssAvailable;
            if (!_ready)
            {
                IllusionLog.WarningOnce("DLSS.Unavailable",
                    $"DLSS: Upscaler unavailable (D3D12={RhiCore.IsD3D12Active}, " +
                    $"NGX=0x{unchecked((uint)RhiCore.NgxDlssInitResult):X8}). Direct3D 12 and an NVIDIA RTX GPU are required.");
            }

            UnityEngine.Shader shader = ResolvePrepareInputsShader();
            if (shader != null)
            {
                _prepareMaterial = CoreUtils.CreateEngineMaterial(shader);
                _copyMaterial = CoreUtils.CreateEngineMaterial(shader);
            }
            else
            {
                _ready = false;
                IllusionLog.Error("DLSS: Missing Hidden/IllusionRP/DLSS/PrepareInputs shader.");
            }
#else
            _ready = false;
#endif

            _modeHistory = ActiveQualityMode;
            _presetHistory = ActivePreset;

            // URP constructs a new IUpscaler on pipeline rebuild without disposing the old one.
            if (_live != null && !ReferenceEquals(_live, this))
                _live.Dispose();
            _live = this;
            RhiDomainReload.RegisterOwner(this);
        }

        ~UnityRHIDLSSUpscaler() => Dispose(false);

        public override string GetName() => UpscalerName;

        public override bool IsTemporalUpscaler() => true;

        public override UpscalerOptions GetOptions() => _options;

        public override bool IsSupportedXR() => true;

        private bool CanRun =>
#if !UNITY_EDITOR || UNITY_EDITOR_WIN
            !_disposed && _ready && _prepareMaterial != null && _copyMaterial != null &&
            RhiCore.IsD3D12Active && RhiCore.IsNgxDlssAvailable;
#else
            false;
#endif

        public override void CalculateJitter(int frameIndex, out Vector2 jitter, out bool allowScaling)
        {
            if (!CanRun)
            {
                jitter = Vector2.zero;
                allowScaling = false;
                _jitter = Vector2.zero;
                return;
            }

            float upscaleRatio = (float)_outputResolution.x / Mathf.Max(1, _inputResolution.x);
            int numPhases = Mathf.Max(1, (int)(8.0f * upscaleRatio * upscaleRatio));
            int haltonIndex = (frameIndex % numPhases) + 1;
            float x = HaltonSequence.Get(haltonIndex, 2) - 0.5f;
            float y = HaltonSequence.Get(haltonIndex, 3) - 0.5f;
            jitter = new Vector2(x, y);
            allowScaling = false;
            _jitter = jitter;
        }

        public override void NegotiatePreUpscaleResolution(ref Vector2Int preUpscaleResolution,
            Vector2Int postUpscaleResolution)
        {
            _outputResolution = postUpscaleResolution;
            UpscalerMode mode = ActiveQualityMode;

            // URP only runs temporal IUpscaler passes for Game cameras. Keep native size for others or when DLSS is unavailable.
            if (!CanRun || ShouldKeepNativeResolution())
            {
                preUpscaleResolution = postUpscaleResolution;
                _inputResolution = preUpscaleResolution;
                return;
            }

            if (mode == UpscalerMode.NATIVE || !_options.fixedResolutionMode)
            {
                if (mode == UpscalerMode.NATIVE)
                    preUpscaleResolution = postUpscaleResolution;
                _inputResolution = preUpscaleResolution;
                return;
            }

            if (!RhiCore.QueryDlssOptimalSettings(postUpscaleResolution.x, postUpscaleResolution.y,
                    mode, out int renderWidth, out int renderHeight))
            {
                float scale = DLSSUpscalerOptions.GetFixedRenderScale(_options.qualityMode);
                renderWidth = Mathf.Max(1, Mathf.RoundToInt(postUpscaleResolution.x * scale));
                renderHeight = Mathf.Max(1, Mathf.RoundToInt(postUpscaleResolution.y * scale));
            }

            preUpscaleResolution = new Vector2Int(renderWidth, renderHeight);
            _inputResolution = preUpscaleResolution;
        }

        private static bool ShouldKeepNativeResolution()
        {
            ScriptableRenderer renderer = UniversalRenderPipeline.asset?.scriptableRenderer;
            ContextContainer frameData = renderer?.GetFrameData();
            if (frameData == null || !frameData.Contains<UniversalCameraData>())
                return false;

            Camera camera = frameData.Get<UniversalCameraData>().camera;
            return camera != null && camera.cameraType != CameraType.Game;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!CanRun)
                return;

            UpscalingIO io = frameData.Get<UpscalingIO>();
            if (!io.cameraColor.IsValid() || !io.motionVectorColor.IsValid())
                return;

            TextureHandle sourceDepth = io.cameraDepth;
            if (frameData.Contains<UniversalResourceData>())
            {
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                if (resources.cameraDepthTexture.IsValid())
                    sourceDepth = resources.cameraDepthTexture;
            }
            if (!sourceDepth.IsValid())
                return;

            _inputResolution = io.preUpscaleResolution;
            _outputResolution = io.postUpscaleResolution;

            int renderWidth = io.preUpscaleResolution.x;
            int renderHeight = io.preUpscaleResolution.y;
            int outputWidth = io.postUpscaleResolution.x;
            int outputHeight = io.postUpscaleResolution.y;
            if (renderWidth <= 0 || renderHeight <= 0 || outputWidth <= 0 || outputHeight <= 0)
                return;

            RgTextureDesc colorDesc = io.cameraColor.GetDescriptor(renderGraph);
            RgTextureDesc depthDesc = sourceDepth.GetDescriptor(renderGraph);
            RgTextureDesc motionDesc = io.motionVectorColor.GetDescriptor(renderGraph);
            ResolveEyes(io, colorDesc, out int firstEye, out int eyeCount, out bool texArray);
            if (!_loggedXr && (texArray || firstEye != 0 ||
                (frameData.Contains<UniversalCameraData>() &&
                 frameData.Get<UniversalCameraData>().xr.enabled)))
            {
                _loggedXr = true;
                IllusionLog.Verbose(texArray
                    ? $"DLSS: XR single-pass array ({eyeCount} eyes, {renderWidth}x{renderHeight} -> {outputWidth}x{outputHeight})."
                    : $"DLSS: XR multipass eye {firstEye} ({renderWidth}x{renderHeight} -> {outputWidth}x{outputHeight}).");
            }

            TextureHandle xrOutput = TextureHandle.nullHandle;
            if (texArray)
            {
                RgTextureDesc outputDesc = colorDesc;
                outputDesc.width = outputWidth;
                outputDesc.height = outputHeight;
                outputDesc.msaaSamples = MSAASamples.None;
                outputDesc.useMipMap = false;
                outputDesc.autoGenerateMips = false;
                outputDesc.enableRandomWrite = false;
                outputDesc.filterMode = FilterMode.Bilinear;
                outputDesc.clearBuffer = false;
                outputDesc.colorFormat = GraphicsFormat.R16G16B16A16_SFloat;
                outputDesc.name = "_IllusionDlssXrOutput";
                xrOutput = renderGraph.CreateTexture(outputDesc);
            }

            float motionVectorSign = io.motionVectorDirection ==
                UpscalingIO.MotionVectorDirection.PreviousFrameToCurrentFrame ? -1.0f : 1.0f;
            float motionVectorScaleX = io.motionVectorDomain == UpscalingIO.MotionVectorDomain.NDC
                ? io.motionVectorTextureSize.x : 1.0f;
            float motionVectorScaleY = io.motionVectorDomain == UpscalingIO.MotionVectorDomain.NDC
                ? io.motionVectorTextureSize.y : 1.0f;
            Vector2 userScale = _options.motionVectorScale;
            Camera ownerCamera = frameData.Contains<UniversalCameraData>()
                ? frameData.Get<UniversalCameraData>().camera
                : null;
            PruneDeadContexts();
            bool forceReset = ShouldReset();

            TextureHandle lastOutput = TextureHandle.nullHandle;
            for (int i = 0; i < eyeCount; ++i)
            {
                int eye = firstEye + i;
                if (!TryRecordEye(renderGraph, ownerCamera, io, sourceDepth, renderWidth, renderHeight,
                        outputWidth, outputHeight, eye, texArray, IsTexArray(colorDesc),
                        IsTexArray(depthDesc), IsTexArray(motionDesc), xrOutput,
                        motionVectorSign * motionVectorScaleX * userScale.x,
                        motionVectorSign * motionVectorScaleY * userScale.y,
                        forceReset || io.resetHistory, out lastOutput))
                    return;
            }

            io.cameraColor = texArray ? xrOutput : lastOutput;
            _hasDispatched = true;
            _modeHistory = ActiveQualityMode;
            _presetHistory = ActivePreset;
        }

        private bool TryRecordEye(RenderGraph renderGraph, Camera ownerCamera, UpscalingIO io,
            TextureHandle sourceDepth, int renderWidth, int renderHeight,
            int outputWidth, int outputHeight, int eye, bool texArray,
            bool colorArray, bool depthArray, bool motionArray, TextureHandle xrOutput,
            float motionScaleX, float motionScaleY, bool forceReset, out TextureHandle output)
        {
            output = TextureHandle.nullHandle;
            DLSSCameraContext context;
            try
            {
                context = GetOrCreateContext(ownerCamera, io.cameraInstanceID, eye, renderWidth, renderHeight,
                    outputWidth, outputHeight);
            }
            catch (Exception exception)
            {
                if (!_warnedFailure)
                {
                    _warnedFailure = true;
                    IllusionLog.Error($"DLSS: Resource initialization failed. {exception}");
                }
                return false;
            }

            TextureHandle color = renderGraph.ImportTexture(context.ColorHandle);
            TextureHandle depth = renderGraph.ImportTexture(context.DepthHandle);
            TextureHandle motion = renderGraph.ImportTexture(context.MotionHandle);
            output = renderGraph.ImportTexture(context.OutputHandle);

            using (IRasterRenderGraphBuilder builder =
                renderGraph.AddRasterRenderPass<PreparePassData>(
                    texArray ? $"IllusionRP DLSS Prepare Eye {eye}" : "IllusionRP DLSS Prepare",
                    out PreparePassData prepareData))
            {
                prepareData.Color = io.cameraColor;
                prepareData.Depth = sourceDepth;
                prepareData.Motion = io.motionVectorColor;
                prepareData.Material = _prepareMaterial;
                prepareData.Properties = _prepareProperties;
                prepareData.ColorArray = colorArray;
                prepareData.DepthArray = depthArray;
                prepareData.MotionArray = motionArray;
                prepareData.EyeSlice = eye;
                builder.UseTexture(io.cameraColor, AccessFlags.Read);
                builder.UseTexture(sourceDepth, AccessFlags.Read);
                builder.UseTexture(io.motionVectorColor, AccessFlags.Read);
                builder.SetRenderAttachment(color, 0, AccessFlags.WriteAll);
                builder.SetRenderAttachment(motion, 1, AccessFlags.WriteAll);
                builder.SetRenderAttachment(depth, 2, AccessFlags.WriteAll);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (PreparePassData data, RasterGraphContext rgContext) =>
                {
                    SetKeyword(data.Material, ColorArrayKeyword, data.ColorArray);
                    SetKeyword(data.Material, DepthArrayKeyword, data.DepthArray);
                    SetKeyword(data.Material, MotionArrayKeyword, data.MotionArray);
                    data.Properties.Clear();
                    data.Properties.SetTexture(InputColorId, data.Color);
                    data.Properties.SetTexture(InputDepthId, data.Depth);
                    data.Properties.SetTexture(InputMotionId, data.Motion);
                    data.Properties.SetFloat(EyeSliceId, data.EyeSlice);
                    rgContext.cmd.DrawProcedural(Matrix4x4.identity, data.Material, 0,
                        MeshTopology.Triangles, 3, 1, data.Properties);
                });
            }

            // Seed output with scaled color so C# or native NGX failure never exposes stale or uninitialized data.
            using (IRasterRenderGraphBuilder builder =
                renderGraph.AddRasterRenderPass<CopyPassData>(
                    texArray ? $"IllusionRP DLSS Seed Output Eye {eye}" : "IllusionRP DLSS Seed Output",
                    out CopyPassData seedData))
            {
                seedData.Source = color;
                seedData.Material = _copyMaterial;
                seedData.Properties = _copyProperties;
                builder.UseTexture(color, AccessFlags.Read);
                builder.SetRenderAttachment(output, 0, AccessFlags.WriteAll);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (CopyPassData data, RasterGraphContext rgContext) =>
                {
                    data.Properties.Clear();
                    data.Properties.SetTexture(CopySourceId, data.Source);
                    rgContext.cmd.DrawProcedural(Matrix4x4.identity, data.Material, 1,
                        MeshTopology.Triangles, 3, 1, data.Properties);
                });
            }

            using (IUnsafeRenderGraphBuilder builder =
                renderGraph.AddUnsafePass<DispatchPassData>(
                    texArray ? $"IllusionRP DLSS Eye {eye}" : "IllusionRP DLSS",
                    out DispatchPassData passData, DispatchSampler))
            {
                passData.Upscaler = this;
                passData.Context = context;
                passData.Parameters = context.BeginFrame(io.frameIndex, _jitter,
                    motionScaleX, motionScaleY, ActiveQualityMode, ActivePreset, forceReset);
                builder.UseTexture(color, AccessFlags.Read);
                builder.UseTexture(depth, AccessFlags.Read);
                builder.UseTexture(motion, AccessFlags.Read);
                builder.UseTexture(output, AccessFlags.ReadWrite);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (DispatchPassData data, UnsafeGraphContext unsafeContext) =>
                {
                    try
                    {
                        CommandBuffer commandBuffer =
                            CommandBufferHelpers.GetNativeCommandBuffer(unsafeContext.cmd);
                        data.Context.Record(commandBuffer, data.Parameters);
                    }
                    catch (Exception exception)
                    {
                        if (!data.Upscaler._warnedFailure)
                        {
                            data.Upscaler._warnedFailure = true;
                            IllusionLog.Error($"DLSS: Dispatch failed. {exception}");
                        }
                        data.Context.ResetHistory();
                    }
                });
            }

            if (texArray)
                RecordCopyToSlice(renderGraph, output, xrOutput, eye);
            return true;
        }

        private void RecordCopyToSlice(RenderGraph renderGraph, TextureHandle source,
            TextureHandle destination, int eye)
        {
            using (IRasterRenderGraphBuilder builder =
                renderGraph.AddRasterRenderPass<CopyPassData>(
                    $"IllusionRP DLSS Copy Eye {eye}", out CopyPassData passData))
            {
                passData.Source = source;
                passData.Material = _copyMaterial;
                passData.Properties = _copyProperties;
                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(destination, 0, AccessFlags.ReadWrite, 0, eye);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (CopyPassData data, RasterGraphContext rgContext) =>
                {
                    data.Properties.Clear();
                    data.Properties.SetTexture(CopySourceId, data.Source);
                    rgContext.cmd.DrawProcedural(Matrix4x4.identity, data.Material, 1,
                        MeshTopology.Triangles, 3, 1, data.Properties);
                });
            }
        }

        private static UnityEngine.Shader ResolvePrepareInputsShader()
        {
            var resources = Resources.Load<IllusionRenderPipelineResources>(nameof(IllusionRenderPipelineResources));
            if (resources != null && resources.dlssPrepareInputsShader != null)
                return resources.dlssPrepareInputsShader;
            return UnityEngine.Shader.Find("Hidden/IllusionRP/DLSS/PrepareInputs");
        }

        private static bool IsTexArray(in RgTextureDesc desc) =>
            desc.dimension == UnityEngine.Rendering.TextureDimension.Tex2DArray && desc.slices > 1;

        private static void ResolveEyes(UpscalingIO io, in RgTextureDesc colorDesc,
            out int firstEye, out int eyeCount, out bool texArray)
        {
            firstEye = io.eyeIndex;
            if (io.enableTexArray && IsTexArray(colorDesc))
            {
                eyeCount = Mathf.Max(1, io.numActiveViews);
                texArray = true;
                return;
            }

            eyeCount = 1;
            texArray = false;
        }

        private static void SetKeyword(Material material, string keyword, bool enabled)
        {
            if (enabled)
                material.EnableKeyword(keyword);
            else
                material.DisableKeyword(keyword);
        }

        private UpscalerMode ActiveQualityMode =>
            !_options.fixedResolutionMode && _options.qualityMode == DLSSQualityMode.Native
                ? UpscalerMode.QUALITY
                : (UpscalerMode)_options.qualityMode;

        private DlssPreset ActivePreset => (DlssPreset)_options.preset;

        private bool ShouldReset() =>
            _modeHistory != ActiveQualityMode ||
            _presetHistory != ActivePreset
#if !UNITY_EDITOR || UNITY_EDITOR_WIN
            || (_hasDispatched && (RhiCore.DlssLastCreateResult < 0 || RhiCore.DlssLastEvaluateResult < 0))
#endif
            ;

        private static long MakeContextKey(int cameraInstanceId, int eye) =>
            cameraInstanceId + eye * 100000L;

        private void PruneDeadContexts()
        {
            _deadContextKeys.Clear();
            foreach (KeyValuePair<long, DLSSCameraContext> pair in _contexts)
                if (pair.Value.IsOwnerDestroyed)
                    _deadContextKeys.Add(pair.Key);
            if (_deadContextKeys.Count == 0)
                return;
            RhiCore.WaitForGpuIdle();
            foreach (long key in _deadContextKeys)
            {
                _contexts[key].Dispose();
                _contexts.Remove(key);
            }
            _deadContextKeys.Clear();
        }

        private DLSSCameraContext GetOrCreateContext(Camera ownerCamera, int cameraInstanceId, int eye,
            int renderWidth, int renderHeight, int outputWidth, int outputHeight)
        {
            long key = MakeContextKey(cameraInstanceId, eye);
            if (_contexts.TryGetValue(key, out DLSSCameraContext context))
            {
                if (context.Matches(renderWidth, renderHeight, outputWidth, outputHeight))
                    return context;
                RhiCore.WaitForGpuIdle();
                context.Dispose();
                _contexts.Remove(key);
            }

            context = new DLSSCameraContext(ownerCamera, renderWidth, renderHeight, outputWidth, outputHeight,
                $"Cam{cameraInstanceId}_Eye{eye}");
            _contexts.Add(key, context);
            return context;
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (_disposed)
                return;
            _disposed = true;
            if (ReferenceEquals(_live, this))
                _live = null;
            RhiDomainReload.UnregisterOwner(this);

            if (disposing && _contexts.Count > 0)
                RhiCore.WaitForGpuIdle();
            foreach (DLSSCameraContext context in _contexts.Values)
                context.Release(disposing);
            _contexts.Clear();
            _deadContextKeys.Clear();

            if (!disposing)
                return;
            CoreUtils.Destroy(_prepareMaterial);
            _prepareMaterial = null;
            CoreUtils.Destroy(_copyMaterial);
            _copyMaterial = null;
        }
    }
}
#endif
