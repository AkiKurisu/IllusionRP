using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering
{
    internal sealed class OffscreenCaptureSession : IDisposable
    {
        private static readonly Dictionary<Camera, OffscreenCaptureSession> Captures = new();

        private readonly Camera _camera;
        private IllusionRendererData _rendererData;
        private bool _finalAfterSeed;
        private bool _incomplete;

        internal Camera Source { get; }
        internal RayTracedGlobalIlluminationPass RayTracedGI { private get; set; }
        internal RTHandle PreparedColor;
        internal RTHandle LockedExposure { get; set; }
        internal bool IsSeed { get; private set; }
        internal bool SeedUsesPyramid { get; private set; }
        internal bool SeedSubmitted { get; private set; }
        internal bool Completed { get; private set; }

        internal OffscreenCaptureSession(Camera source, Camera camera)
        {
            Source = source;
            _camera = camera;
            Captures.Add(camera, this);
        }

        internal static OffscreenCaptureSession Get(Camera camera) => Captures.GetValueOrDefault(camera);

        internal void PrepareRender(IllusionRendererData rendererData, bool needsPyramid, bool needsHistoryColor)
        {
            _rendererData = rendererData;
            IsSeed = !_finalAfterSeed && (needsPyramid || needsHistoryColor);
            if (IsSeed)
                SeedUsesPyramid = needsPyramid;
        }

        internal void BeginFinalRender()
        {
            if (!SeedSubmitted || _finalAfterSeed)
                throw new InvalidOperationException("A capture final render requires one submitted seed.");
            _finalAfterSeed = true;
        }

        internal RTHandle GetSeedColor() => SeedUsesPyramid
            ? _rendererData.GetCurrentFrameRT((int)IllusionFrameHistoryType.ColorBufferMipChain)
            : PreparedColor;

        /// <summary>Selected work was skipped, so no later submission completes this capture.</summary>
        internal void MarkIncomplete() => _incomplete = true;

        internal void MarkSubmitted()
        {
            if (_incomplete)
                return;
            if (IsSeed)
                SeedSubmitted = true;
            else
                Completed = true;
        }

        public void Dispose()
        {
            Captures.Remove(_camera);
            RayTracedGI?.RetireOffscreenContext(_camera.GetInstanceID());
            _rendererData?.ReleaseOffscreenCaptureCamera(_camera);
            PreparedColor?.Release();
        }
    }

    public partial class IllusionRendererFeature
    {
        private readonly OffscreenCaptureCompletionPass _offscreenCaptureCompletionPass = new();

        private sealed class OffscreenCaptureCompletionPass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                public OffscreenCaptureSession Capture;
            }

            public OffscreenCaptureCompletionPass()
            {
                renderPassEvent = RenderPassEvent.AfterRendering + 1;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var camera = frameData.Get<UniversalCameraData>().camera;
                var capture = OffscreenCaptureSession.Get(camera);
                if (capture == null)
                    return;

                var seedColor = capture.IsSeed ? capture.GetSeedColor() : null;
                if (capture.IsSeed && seedColor == null)
                    return;

                using var builder = graph.AddRasterRenderPass<PassData>("Complete Offscreen Capture", out var pass);
                pass.Capture = capture;
                if (seedColor != null)
                    builder.UseTexture(graph.ImportTexture(seedColor));
                else
                    builder.UseTexture(frameData.Get<UniversalResourceData>().activeColorTexture);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (PassData data, RasterGraphContext _) => data.Capture.MarkSubmitted());
            }
        }
    }
}
