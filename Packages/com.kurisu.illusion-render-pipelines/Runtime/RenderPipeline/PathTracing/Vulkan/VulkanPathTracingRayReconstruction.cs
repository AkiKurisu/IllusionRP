// DLSS Ray Reconstruction for Realtime path tracing on Vulkan, through the io.davud.vulkan-rt package.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using VulkanRT.Dlss;

namespace Illusion.Rendering.PathTracing.Vulkan
{
    internal sealed class VulkanPathTracingRayReconstruction : IPathTracingRayReconstruction
    {
        private class PassData
        {
            internal RayReconstruction RayReconstruction;
            internal RayReconstructionFrame Frame;
        }

        private readonly Dictionary<EntityId, CameraContext> _contexts = new();

        private readonly ProfilingSampler _sampler = new("Path Tracing Ray Reconstruction");

        private bool _reportedFailure;

        public bool IsAvailable => RayReconstruction.IsAvailable;

        public void Record(RenderGraph renderGraph, Camera camera, in PathTracingRayReconstructionInputs inputs, bool resetHistory)
        {
            EntityId id = camera.GetEntityId();
            if (!_contexts.TryGetValue(id, out var context))
                _contexts.Add(id, context = new CameraContext());
            if (context.RayReconstruction.Failed && !_reportedFailure)
            {
                _reportedFailure = true;
                IllusionLog.Error("Path Tracing: DLSS Ray Reconstruction failed on Vulkan, see Logs/VulkanRT.log.");
            }

            using var builder = renderGraph.AddUnsafePass<PassData>("Path Tracing Ray Reconstruction", out var passData, _sampler);
            passData.RayReconstruction = context.RayReconstruction;
            passData.Frame = context.BuildFrame(inputs, resetHistory);
            builder.UseTexture(renderGraph.ImportTexture(inputs.Color));
            builder.UseTexture(renderGraph.ImportTexture(inputs.MotionVectors));
            builder.UseTexture(renderGraph.ImportTexture(inputs.Depth));
            builder.UseTexture(renderGraph.ImportTexture(inputs.DiffuseAlbedo));
            builder.UseTexture(renderGraph.ImportTexture(inputs.SpecularAlbedo));
            builder.UseTexture(renderGraph.ImportTexture(inputs.NormalsAndRoughness));
            builder.UseTexture(renderGraph.ImportTexture(inputs.SpecularMotionVectors));
            builder.UseTexture(renderGraph.ImportTexture(inputs.Output), AccessFlags.WriteAll);
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PassData data, UnsafeGraphContext graphContext) =>
                data.RayReconstruction.Evaluate(CommandBufferHelpers.GetNativeCommandBuffer(graphContext.cmd), data.Frame));
        }

        // The plugin keeps a released feature alive until the GPU is done with it.
        public void Release(EntityId cameraId)
        {
            if (_contexts.Remove(cameraId, out var context))
                context.Dispose();
        }

        public void Dispose()
        {
            foreach (var context in _contexts.Values)
                context.Dispose();
            _contexts.Clear();
        }

        private sealed class CameraContext
        {
            private readonly RenderTexture[] _sources = new RenderTexture[8];
            private readonly Vector2Int[] _sizes = new Vector2Int[8];
            private readonly System.IntPtr[] _natives = new System.IntPtr[8];

            public readonly RayReconstruction RayReconstruction = new();

            public RayReconstructionFrame BuildFrame(in PathTracingRayReconstructionInputs inputs, bool resetHistory)
            {
                var frame = new RayReconstructionFrame
                {
                    renderWidth = (ushort)inputs.Width,
                    renderHeight = (ushort)inputs.Height,
                    outputWidth = (ushort)inputs.OutputWidth,
                    outputHeight = (ushort)inputs.OutputHeight,
                    quality = inputs.Quality switch
                    {
                        PathTracingRayReconstructionQuality.Quality => RayReconstructionQuality.Quality,
                        PathTracingRayReconstructionQuality.Balanced => RayReconstructionQuality.Balanced,
                        PathTracingRayReconstructionQuality.Performance => RayReconstructionQuality.Performance,
                        PathTracingRayReconstructionQuality.UltraPerformance => RayReconstructionQuality.UltraPerformance,
                        _ => RayReconstructionQuality.DLAA
                    },
                    // Reversed-Z hardware depth, motion vectors in render pixels.
                    featureFlags = RayReconstructionFlags.HDR | RayReconstructionFlags.DepthInverted | RayReconstructionFlags.MotionVectorsLowRes |
                        RayReconstructionFlags.AutoExposure,
                    // Y flipped, like the UnityRHI backend; picked by comparing against a converged Reference frame.
                    jitter = new Vector2(inputs.Jitter.x, -inputs.Jitter.y),
                    motionVectorScale = Vector2.one,
                    worldToView = inputs.WorldToView,
                    viewToClip = inputs.ViewToClip,
                    Reset = resetHistory,
                    SpecularMotion = true
                };
                Set(ref frame, RayReconstructionTexture.Color, inputs.Color);
                Set(ref frame, RayReconstructionTexture.Output, inputs.Output);
                Set(ref frame, RayReconstructionTexture.MotionVectors, inputs.MotionVectors);
                Set(ref frame, RayReconstructionTexture.Depth, inputs.Depth);
                Set(ref frame, RayReconstructionTexture.DiffuseAlbedo, inputs.DiffuseAlbedo);
                Set(ref frame, RayReconstructionTexture.SpecularAlbedo, inputs.SpecularAlbedo);
                Set(ref frame, RayReconstructionTexture.NormalRoughness, inputs.NormalsAndRoughness);
                Set(ref frame, RayReconstructionTexture.SpecularMotionOrHitDistance, inputs.SpecularMotionVectors);
                return frame;
            }

            // GetNativeTexturePtr waits for the render thread, so it only runs when the target changes.
            private void Set(ref RayReconstructionFrame frame, RayReconstructionTexture slot, RTHandle handle)
            {
                int i = (int)slot;
                var texture = handle.rt;
                var size = new Vector2Int(texture.width, texture.height);
                if (_sources[i] != texture || _sizes[i] != size || _natives[i] == System.IntPtr.Zero)
                {
                    _sources[i] = texture;
                    _sizes[i] = size;
                    _natives[i] = texture.GetNativeTexturePtr();
                }
                frame.SetTexture(slot, _natives[i]);
            }

            public void Dispose() => RayReconstruction.Dispose();
        }
    }
}
