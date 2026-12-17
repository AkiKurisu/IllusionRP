// Denoises the ray traced indirect lighting with NRD on Vulkan, through the io.davud.vulkan-rt package.
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using VulkanRT.Nrd;

namespace Illusion.Rendering.RayTracedGlobalIllumination.Vulkan
{
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    internal static class VulkanRayTracedGIRegistration
    {
        static VulkanRayTracedGIRegistration() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan)
                RayTracedGIDenoiserLoader.Register(() => new VulkanRayTracedGIDenoiser());
        }
    }

    internal sealed class VulkanRayTracedGIDenoiser : IRayTracedGIDenoiser
    {
        private class PassData
        {
            internal CameraContext Context;
            internal NrdFrameData Frame;
        }

        private readonly Dictionary<EntityId, CameraContext> _contexts = new();

        private readonly ProfilingSampler _sampler = new("Ray Traced GI Denoise");

        public bool IsAvailable => NrdDenoiser.IsAvailable;

        public void Record(RenderGraph renderGraph, Camera camera, in RayTracedGIDenoiserInputs inputs, bool resetHistory)
        {
            EntityId id = camera.GetEntityId();
            if (!_contexts.TryGetValue(id, out var context))
                _contexts.Add(id, context = new CameraContext());

            using var builder = renderGraph.AddUnsafePass<PassData>("Ray Traced GI Denoise", out var passData, _sampler);
            passData.Context = context;
            passData.Frame = context.BuildFrame(inputs, resetHistory);
            builder.UseTexture(renderGraph.ImportTexture(inputs.ViewZ));
            builder.UseTexture(renderGraph.ImportTexture(inputs.NormalRoughness));
            builder.UseTexture(renderGraph.ImportTexture(inputs.MotionVectors));
            builder.UseTexture(renderGraph.ImportTexture(inputs.Diffuse));
            builder.UseTexture(renderGraph.ImportTexture(inputs.Output), AccessFlags.WriteAll);
            if (inputs.Specular != null)
            {
                builder.UseTexture(renderGraph.ImportTexture(inputs.Specular));
                builder.UseTexture(renderGraph.ImportTexture(inputs.SpecularOutput), AccessFlags.WriteAll);
            }
            builder.AllowPassCulling(false);
            builder.AllowGlobalStateModification(true);
            builder.SetRenderFunc(static (PassData data, UnsafeGraphContext graphContext) =>
                data.Context.Denoiser.Denoise(CommandBufferHelpers.GetNativeCommandBuffer(graphContext.cmd), data.Frame));
        }

        // The plugin keeps a released instance alive until the GPU is done with it, so there is nothing to wait for.
        public void Release(EntityId cameraId, bool gpuCompleted = false)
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
            private readonly Dictionary<ResourceType, (RenderTexture Texture, Vector2Int Size, System.IntPtr Native)> _textures = new();

            public NrdDenoiser Denoiser { get; private set; }

            private Denoiser _kind;
            private bool _hasPrevious;
            private Matrix4x4 _previousWorldToView, _previousViewToClip;
            private float2 _previousJitter;
            private int _previousWidth, _previousHeight;

            public NrdFrameData BuildFrame(in RayTracedGIDenoiserInputs inputs, bool resetHistory)
            {
                bool specular = inputs.Specular != null;
                var kind = inputs.Denoiser == RayTracedGIDenoiser.Reblur
                    ? specular ? VulkanRT.Nrd.Denoiser.REBLUR_DIFFUSE_SPECULAR : VulkanRT.Nrd.Denoiser.REBLUR_DIFFUSE
                    : specular ? VulkanRT.Nrd.Denoiser.RELAX_DIFFUSE_SPECULAR : VulkanRT.Nrd.Denoiser.RELAX_DIFFUSE;
                if (Denoiser == null || kind != _kind)
                {
                    Denoiser?.Dispose();
                    Denoiser = new NrdDenoiser(kind);
                    _kind = kind;
                    _hasPrevious = false;
                }

                if (!_hasPrevious || resetHistory || _previousWidth != inputs.Width || _previousHeight != inputs.Height)
                {
                    _previousWorldToView = inputs.WorldToView;
                    _previousViewToClip = inputs.ViewToClip;
                    _previousJitter = inputs.Jitter;
                    _previousWidth = inputs.Width;
                    _previousHeight = inputs.Height;
                }

                var data = NrdFrameData.Create(inputs.Width, inputs.Height);
                ref var common = ref data.commonSettings;
                common.viewToClipMatrix = inputs.ViewToClip;
                common.viewToClipMatrixPrev = _previousViewToClip;
                common.worldToViewMatrix = inputs.WorldToView;
                common.worldToViewMatrixPrev = _previousWorldToView;
                // URP motion vectors hold the current minus the previous UV; without them NRD takes the camera motion from the matrices.
                common.motionVectorScale = inputs.ScreenMotion ? new float3(-1.0f, -1.0f, 0.0f) : float3.zero;
                common.isMotionVectorInWorldSpace = !inputs.ScreenMotion;
                common.cameraJitter = inputs.Jitter;
                common.cameraJitterPrev = _previousJitter;
                unsafe
                {
                    common.resourceSize[0] = (ushort)inputs.Width;
                    common.resourceSize[1] = (ushort)inputs.Height;
                    common.rectSize[0] = (ushort)inputs.Width;
                    common.rectSize[1] = (ushort)inputs.Height;
                    common.resourceSizePrev[0] = (ushort)_previousWidth;
                    common.resourceSizePrev[1] = (ushort)_previousHeight;
                    common.rectSizePrev[0] = (ushort)_previousWidth;
                    common.rectSizePrev[1] = (ushort)_previousHeight;
                }
                common.denoisingRange = inputs.DenoisingRange;
                common.accumulationMode = !_hasPrevious || resetHistory ? AccumulationMode.CLEAR_AND_RESTART : AccumulationMode.CONTINUE;
                // The checkerboard field of NRD follows this frame index, so it must be the one the resampling passes use.
                common.frameIndex = inputs.FrameIndex;

                data.denoiserCount = 1;
                ref var entry = ref NrdFrameData.GetEntry(ref data, 0);
                entry.identifier = 0;
                entry.denoiser = _kind;
                var checkerboardMode = inputs.Checkerboard ? CheckerboardMode.BLACK : CheckerboardMode.OFF;
                if (_kind is VulkanRT.Nrd.Denoiser.REBLUR_DIFFUSE or VulkanRT.Nrd.Denoiser.REBLUR_DIFFUSE_SPECULAR)
                {
                    var settings = ReblurSettings._default;
                    settings.checkerboardMode = checkerboardMode;
                    entry.Write(settings);
                }
                else
                {
                    var settings = RelaxSettings._default;
                    settings.checkerboardMode = checkerboardMode;
                    settings.enableAntiFirefly = true;
                    entry.Write(settings);
                }

                data.AddResource(ResourceType.IN_VIEWZ, Native(ResourceType.IN_VIEWZ, inputs.ViewZ));
                data.AddResource(ResourceType.IN_NORMAL_ROUGHNESS, Native(ResourceType.IN_NORMAL_ROUGHNESS, inputs.NormalRoughness));
                data.AddResource(ResourceType.IN_MV, Native(ResourceType.IN_MV, inputs.MotionVectors));
                data.AddResource(ResourceType.IN_DIFF_RADIANCE_HITDIST, Native(ResourceType.IN_DIFF_RADIANCE_HITDIST, inputs.Diffuse));
                data.AddResource(ResourceType.OUT_DIFF_RADIANCE_HITDIST, Native(ResourceType.OUT_DIFF_RADIANCE_HITDIST, inputs.Output));
                if (specular)
                {
                    data.AddResource(ResourceType.IN_SPEC_RADIANCE_HITDIST, Native(ResourceType.IN_SPEC_RADIANCE_HITDIST, inputs.Specular));
                    data.AddResource(ResourceType.OUT_SPEC_RADIANCE_HITDIST, Native(ResourceType.OUT_SPEC_RADIANCE_HITDIST, inputs.SpecularOutput));
                }

                _hasPrevious = true;
                _previousWorldToView = inputs.WorldToView;
                _previousViewToClip = inputs.ViewToClip;
                _previousJitter = inputs.Jitter;
                _previousWidth = inputs.Width;
                _previousHeight = inputs.Height;
                return data;
            }

            // GetNativeTexturePtr waits for the render thread, so it only runs when the target changes.
            private System.IntPtr Native(ResourceType type, RTHandle handle)
            {
                var texture = handle.rt;
                var size = new Vector2Int(texture.width, texture.height);
                if (_textures.TryGetValue(type, out var cached) && cached.Texture == texture && cached.Size == size)
                    return cached.Native;
                System.IntPtr native = texture.GetNativeTexturePtr();
                _textures[type] = (texture, size, native);
                return native;
            }

            public void Dispose()
            {
                Denoiser?.Dispose();
                Denoiser = null;
                _textures.Clear();
            }
        }
    }
}
