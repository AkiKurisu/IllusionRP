#if ENABLE_UPSCALER_FRAMEWORK
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Illusion.Rendering.PostProcessing;
using global::UnityRhi;
using RgTextureDesc = UnityEngine.Rendering.RenderGraphModule.TextureDesc;

namespace Illusion.Rendering.UnityRHI
{
    public sealed class UnityRHIDLSSUpscaler : AbstractUpscaler, IDisposable
    {
        public const string UpscalerId = DLSSSuperResolution.UpscalerId;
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

        private readonly MaterialPropertyBlock _prepareProperties = new();
        private readonly MaterialPropertyBlock _copyProperties = new();
        private static UnityRHIDLSSUpscaler _live;
        private Material _prepareMaterial;
        private Material _copyMaterial;
        private bool _ready;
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

        public UnityRHIDLSSUpscaler()
        {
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

            // URP constructs a new IUpscaler on pipeline rebuild without disposing the old one.
            if (_live != null && !ReferenceEquals(_live, this))
                _live.Dispose();
            _live = this;
            RhiDomainReload.RegisterOwner(this);
        }

        ~UnityRHIDLSSUpscaler() => Dispose(false);

        public override string upscalerId => UpscalerId;
        public override string name => UpscalerName;
        public override bool isTemporal => true;
        public override bool supportsSharpening => false;
        public override bool hasQualityMode => true;
        public override bool isSupportedOnDevice => CanRun;

        public override IUpscalerContext CreateContext(UpscalerOptions options, Vector2Int displayResolution)
            => new ViewContext(displayResolution);

        private bool CanRun =>
#if !UNITY_EDITOR || UNITY_EDITOR_WIN
            !_disposed && _ready && _prepareMaterial != null && _copyMaterial != null &&
            RhiCore.IsD3D12Active && RhiCore.IsNgxDlssAvailable;
#else
            false;
#endif

        public override void CalculateJitter(int frameIndex, float upscaleRatio, out Vector2 jitter, out bool allowScaling)
        {
            if (!CanRun)
            {
                jitter = Vector2.zero;
                allowScaling = false;
                return;
            }

            int numPhases = Mathf.Max(1, (int)(8.0f * upscaleRatio * upscaleRatio));
            int haltonIndex = (frameIndex % numPhases) + 1;
            float x = HaltonSequence.Get(haltonIndex, 2) - 0.5f;
            float y = HaltonSequence.Get(haltonIndex, 3) - 0.5f;
            jitter = new Vector2(x, y);
            allowScaling = false;
        }

        public override UpscalerResolutionInfo GetResolutionInfo(Vector2Int displayResolution, UpscalerOptions options)
        {
            if (!CanRun || options is not DLSSUpscalerOptions dlss)
                return UpscalerResolutionInfo.Fixed(displayResolution);
            if (dlss.UsesCustomScaling)
                return base.GetResolutionInfo(displayResolution, options);
            var qualityMode = dlss.ActiveQualityMode;
            if (qualityMode == DLSSQualityMode.Native)
                return UpscalerResolutionInfo.Fixed(displayResolution);

            if (!RhiCore.QueryDlssOptimalSettings(displayResolution.x, displayResolution.y,
                    (UpscalerMode)qualityMode, out int width, out int height))
            {
                float scale = DLSSUpscalerOptions.GetFixedRenderScale(qualityMode);
                width = Mathf.Max(1, Mathf.RoundToInt(displayResolution.x * scale));
                height = Mathf.Max(1, Mathf.RoundToInt(displayResolution.y * scale));
            }

            return UpscalerResolutionInfo.Fixed(new Vector2Int(width, height));
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            UpscalingIO io = frameData.Get<UpscalingIO>();
            RecordUpscale(renderGraph, frameData, io);
            if (io.cameraColor.IsValid() && frameData.Contains<ConvolutionBloomPass.PostUpscaleRequest>())
                frameData.Get<ConvolutionBloomPass.PostUpscaleRequest>().Execute(renderGraph, io.cameraColor);
        }

        private void RecordUpscale(RenderGraph renderGraph, ContextContainer frameData, UpscalingIO io)
        {
            if (!CanRun || !io.cameraColor.IsValid() || !io.motionVectorColor.IsValid())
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

            var options = (DLSSUpscalerOptions)io.options;

            int renderWidth = io.preUpscaleResolution.x;
            int renderHeight = io.preUpscaleResolution.y;
            int outputWidth = io.postUpscaleResolution.x;
            int outputHeight = io.postUpscaleResolution.y;
            if (renderWidth <= 0 || renderHeight <= 0 || outputWidth <= 0 || outputHeight <= 0)
                return;

            RgTextureDesc colorDesc = io.cameraColor.GetDescriptor(renderGraph);
            RgTextureDesc depthDesc = sourceDepth.GetDescriptor(renderGraph);
            RgTextureDesc motionDesc = io.motionVectorColor.GetDescriptor(renderGraph);
            var cameraData = frameData.Get<UniversalCameraData>();
            bool texArray = io.enableTexArray && IsTexArray(colorDesc);
            int firstEye = cameraData.xr.enabled && !cameraData.xr.singlePassEnabled ? cameraData.xr.multipassId : 0;
            int eyeCount = texArray ? Mathf.Max(1, io.numActiveViews) : 1;
            if (!_loggedXr && cameraData.xr.enabled)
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
            Vector2 userScale = options.motionVectorScale;

            TextureHandle lastOutput = TextureHandle.nullHandle;
            for (int i = 0; i < eyeCount; ++i)
            {
                int eye = firstEye + i;
                if (!TryRecordEye(renderGraph, io, sourceDepth, renderWidth, renderHeight,
                        outputWidth, outputHeight, eye, texArray, IsTexArray(colorDesc),
                        IsTexArray(depthDesc), IsTexArray(motionDesc), xrOutput,
                        motionVectorSign * motionVectorScaleX * userScale.x,
                        motionVectorSign * motionVectorScaleY * userScale.y,
                        options, out lastOutput))
                    return;
            }

            io.cameraColor = texArray ? xrOutput : lastOutput;
        }

        private bool TryRecordEye(RenderGraph renderGraph, UpscalingIO io,
            TextureHandle sourceDepth, int renderWidth, int renderHeight,
            int outputWidth, int outputHeight, int eye, bool texArray,
            bool colorArray, bool depthArray, bool motionArray, TextureHandle xrOutput,
            float motionScaleX, float motionScaleY, DLSSUpscalerOptions options, out TextureHandle output)
        {
            output = TextureHandle.nullHandle;
            DLSSCameraContext context;
            try
            {
                context = ((ViewContext)io.context).GetEye(io.cameraInstanceID, eye, renderWidth, renderHeight,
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
                var mode = options.UsesCustomScaling && options.qualityMode == DLSSQualityMode.Native
                    ? UpscalerMode.QUALITY : (UpscalerMode)options.ActiveQualityMode;
                passData.Parameters = context.BeginFrame(io.frameIndex, io.subpixelJitter,
                    motionScaleX, motionScaleY, mode, (DlssPreset)options.ActivePreset, io.resetHistory);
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

        private static void SetKeyword(Material material, string keyword, bool enabled)
        {
            if (enabled)
                material.EnableKeyword(keyword);
            else
                material.DisableKeyword(keyword);
        }

        private sealed class ViewContext : IUpscalerContext, IDisposable
        {
            private readonly System.Collections.Generic.Dictionary<int, DLSSCameraContext> _eyes = new();

            public Vector2Int createdForDisplayResolution { get; }
            public int lastUsedFrame { get; set; }

            public ViewContext(Vector2Int displayResolution)
            {
                createdForDisplayResolution = displayResolution;
                RhiDomainReload.RegisterOwner(this);
            }

            public bool IsValidForOptions(UpscalerOptions options) => options is DLSSUpscalerOptions;

            public DLSSCameraContext GetEye(ulong cameraId, int eye, int width, int height, int outputWidth, int outputHeight)
            {
                if (_eyes.TryGetValue(eye, out var context))
                {
                    if (context.Matches(width, height, outputWidth, outputHeight))
                        return context;
                    RhiCore.WaitForGpuIdle();
                    context.Dispose();
                    _eyes.Remove(eye);
                }

                context = new DLSSCameraContext(width, height, outputWidth, outputHeight, $"Cam{cameraId}_Eye{eye}");
                _eyes.Add(eye, context);
                return context;
            }

            public void Cleanup(CommandBuffer cmd) => Dispose();

            public void Dispose()
            {
                RhiDomainReload.UnregisterOwner(this);
                if (_eyes.Count == 0)
                    return;

                RhiCore.WaitForGpuIdle();
                foreach (var context in _eyes.Values)
                    context.Dispose();
                _eyes.Clear();
            }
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
