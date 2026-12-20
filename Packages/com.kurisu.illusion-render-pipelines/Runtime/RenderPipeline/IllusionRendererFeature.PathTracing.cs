using System.Collections.Generic;
using Illusion.Rendering.PathTracing;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering
{
    public partial class IllusionRendererFeature
    {
        private const int RasterSuppressionFrames = 4;

        [SerializeField, Tooltip("Enable path tracing when its Volume is active and the device supports ray tracing.")]
        public bool pathTracing;

        private PathTracingSharedScene _rayTracingScene;

        private PathTracingPass _pathTracingPass;

        private RayTracedGlobalIlluminationPass _rayTracedGlobalIlluminationPass;

        private VolumeStack _pathTracingVolumeStack;

        private readonly Dictionary<Camera, int> _pathTracedCameras = new();

        private readonly Dictionary<Camera, SuppressedCameraState> _suppressedCameras = new();

        private readonly List<Camera> _staleCameras = new();

        private bool _rayReconstructionReported;

        private struct SuppressedCameraState
        {
            public int CullingMask;
            public DepthTextureMode DepthTextureMode;
            public AntialiasingMode Antialiasing;
            public bool RenderShadows;
            public DepthOfField DepthOfField;
            public DepthOfFieldMode DepthOfFieldMode;
        }

        public bool IsPathTracingAvailable => pathTracing && _pathTracingPass != null;

        /// <summary>
        /// Whether ray traced global illumination can run on this device with its NRD denoisers.
        /// </summary>
        public bool IsRayTracedGlobalIlluminationAvailable => rayTracedGlobalIllumination && _rayTracedGlobalIlluminationPass is { IsDenoiserLoaded: true };

        public bool IsPathTracingRayReconstructionAvailable => _pathTracingPass is { IsRayReconstructionAvailable: true };

        private void CreateRayTracingPasses()
        {
            DisposeRayTracingPasses();
            var resources = _renderPipelineResources;
            if (!(pathTracing || rayTracedGlobalIllumination) || !PathTracingSharedScene.IsSupported || !PathTracingSharedScene.HasResources(resources))
                return;
            _rayTracingScene = new PathTracingSharedScene(resources);
            RenderPipelineManager.beginContextRendering += ReleaseUnusedRayTracingResources;
            if (rayTracedGlobalIllumination && RayTracedGlobalIlluminationPass.HasResources(resources))
                _rayTracedGlobalIlluminationPass = new RayTracedGlobalIlluminationPass(resources, _rendererData, _rayTracingScene);
            if (!pathTracing || !resources.pathTracingAccumulationCS || !resources.pathTracingOutputShader || !resources.pathTracingRealtimeCS)
                return;
            _pathTracingPass = new PathTracingPass(resources, _rendererData, _rayTracingScene);
            RenderPipelineManager.beginContextRendering += RestoreStaleCameras;
            RenderPipelineManager.beginCameraRendering += SuppressRasterForPathTracing;
            RenderPipelineManager.endCameraRendering += RestoreRasterAfterPathTracing;
        }

        private void DisposeRayTracingPasses()
        {
            if (_rayTracingScene == null)
                return;
            RenderPipelineManager.beginContextRendering -= ReleaseUnusedRayTracingResources;
            if (_pathTracingPass != null)
            {
                RenderPipelineManager.beginContextRendering -= RestoreStaleCameras;
                RenderPipelineManager.beginCameraRendering -= SuppressRasterForPathTracing;
                RenderPipelineManager.endCameraRendering -= RestoreRasterAfterPathTracing;
                RestoreSuppressedCameras();
                _pathTracedCameras.Clear();
                _pathTracingVolumeStack?.Dispose();
                _pathTracingVolumeStack = null;
                SafeDispose(ref _pathTracingPass);
            }
            SafeDispose(ref _rayTracedGlobalIlluminationPass);
            SafeDispose(ref _rayTracingScene);
        }

        private void ReleaseUnusedRayTracingResources(ScriptableRenderContext context, List<Camera> cameras)
        {
            _pathTracingPass?.ReleaseUnused();
            _rayTracedGlobalIlluminationPass?.ReleaseUnused();
            _rayTracingScene.ReleaseUnused();
        }

        private bool TryEnqueuePathTracing(ScriptableRenderer renderer, ref RenderingData renderingData,
            IllusionRuntimeRenderingConfig config, bool useConvolutionBloom, bool isPostProcessEnabled)
        {
            var camera = renderingData.cameraData.camera;
            if (!IsPathTracingActive(camera, config, VolumeManager.instance.stack))
                return false;

            _pathTracedCameras[camera] = PathTracingFrame.HistoryIndex;
            if (!_suppressedCameras.TryGetValue(camera, out var state))
                return false;

            var lens = PathTracingLens.From(camera, isPostProcessEnabled, VolumeManager.instance.stack);
            _pathTracingPass.Lens = lens;
            if (lens.IsThinLens && !state.DepthOfField)
            {
                state.DepthOfField = VolumeManager.instance.stack.GetComponent<DepthOfField>();
                state.DepthOfFieldMode = state.DepthOfField.mode.value;
                state.DepthOfField.mode.value = DepthOfFieldMode.Off;
                _suppressedCameras[camera] = state;
            }

            renderer.EnqueuePass(_setupPass);
            _wetSurfaceResetPass.SetEnabled(false);
            renderer.EnqueuePass(_wetSurfaceResetPass);
            renderer.EnqueuePass(_advancedTonemappingPass);
            renderer.EnqueuePass(_pathTracingPass);
            if (useConvolutionBloom)
                renderer.EnqueuePass(_convolutionBloomPass);
            renderer.EnqueuePass(_exposurePass);
            renderer.EnqueuePass(_processingPostPass);
            EnqueueDLSSNeuralRendering(renderer, ref renderingData, config, isPostProcessEnabled);
            return true;
        }

        private bool IsPathTracingActive(Camera camera, IllusionRuntimeRenderingConfig config, VolumeStack stack)
        {
            if (_pathTracingPass == null || !isActive || !config.EnablePathTracing || !IsPathTracingCamera(camera))
                return false;
            var volume = stack.GetComponent<PathTracing.PathTracing>();
            if (volume == null || !volume.IsActive())
                return false;
            if (PathTracingPass.UsesRealtime(camera, volume) && volume.rayReconstruction.value && !_pathTracingPass.IsRayReconstructionAvailable)
            {
                if (!_rayReconstructionReported)
                {
                    _rayReconstructionReported = true;
                    IllusionLog.Warning("Path Tracing: Realtime mode needs DLSS Ray Reconstruction, which is not available (it needs an NVIDIA RTX GPU and either the UnityRHI package on Direct3D 12 or io.davud.vulkan-rt on Vulkan); the camera stays raster. Turn Ray Reconstruction off in the Path Tracing Volume to see the raw Realtime frame.");
                }
                return false;
            }
            return true;
        }

        private bool UseRayTracedGlobalIllumination(Camera camera, IllusionRuntimeRenderingConfig config, bool isDeferred)
        {
            if (_rayTracedGlobalIlluminationPass == null || isDeferred || !config.EnableRayTracedGlobalIllumination || !IsPathTracingCamera(camera))
                return false;
            var volume = VolumeManager.instance.stack.GetComponent<RayTracedGlobalIllumination>();
            return volume != null && volume.enable.value && _rayTracedGlobalIlluminationPass.IsDenoiserAvailable(volume.denoiser.value);
        }

        private static bool IsPathTracingCamera(Camera camera)
        {
#if UNITY_EDITOR
            if (PathTracingInlineResources.Suspended) return false;
#endif
            if (camera.cameraType == CameraType.SceneView)
                return true;
            if (camera.cameraType != CameraType.Game)
                return false;
            if (camera.targetTexture && camera.targetTexture.format == RenderTextureFormat.Depth)
                return false;
            return !camera.TryGetComponent(out UniversalAdditionalCameraData cameraData) || cameraData.renderType == CameraRenderType.Base;
        }

        private void SuppressRasterForPathTracing(ScriptableRenderContext context, Camera camera)
        {
            if (!_pathTracedCameras.TryGetValue(camera, out int lastFrame) || PathTracingFrame.HistoryIndex - lastFrame > RasterSuppressionFrames)
                return;

            _pathTracingVolumeStack ??= VolumeManager.instance.CreateStack();
            LayerMask layerMask = 1;
            Transform trigger = camera.transform;
            if (camera.TryGetComponent(out UniversalAdditionalCameraData cameraData))
            {
                layerMask = cameraData.volumeLayerMask;
                if (cameraData.volumeTrigger)
                    trigger = cameraData.volumeTrigger;
            }
            VolumeManager.instance.Update(_pathTracingVolumeStack, trigger, layerMask);
            if (!IsPathTracingActive(camera, IllusionRuntimeRenderingConfig.Get(), _pathTracingVolumeStack))
                return;

            var state = new SuppressedCameraState { CullingMask = camera.cullingMask, DepthTextureMode = camera.depthTextureMode };
            camera.cullingMask = 0;
            if (PathTracingPass.UsesRealtime(camera, _pathTracingVolumeStack.GetComponent<PathTracing.PathTracing>()))
                camera.depthTextureMode |= DepthTextureMode.MotionVectors;
            if (cameraData)
            {
                state.Antialiasing = cameraData.antialiasing;
                state.RenderShadows = cameraData.renderShadows;
                cameraData.antialiasing = AntialiasingMode.None;
                cameraData.renderShadows = false;
            }
            _suppressedCameras[camera] = state;
        }

        private void RestoreRasterAfterPathTracing(ScriptableRenderContext context, Camera camera)
        {
            if (_suppressedCameras.Remove(camera, out var state))
                RestoreCamera(camera, state);
        }

        private void RestoreStaleCameras(ScriptableRenderContext context, List<Camera> cameras)
        {
            RestoreSuppressedCameras();
            _staleCameras.Clear();
            foreach (var pair in _pathTracedCameras)
            {
                if (!pair.Key || PathTracingFrame.HistoryIndex - pair.Value > RasterSuppressionFrames)
                    _staleCameras.Add(pair.Key);
            }
            foreach (var camera in _staleCameras)
                _pathTracedCameras.Remove(camera);
            if (_pathTracedCameras.Count == 0)
                _rayTracingScene.SkinnedUpdates.Restore();
        }

        private void RestoreSuppressedCameras()
        {
            foreach (var pair in _suppressedCameras)
            {
                if (pair.Key)
                    RestoreCamera(pair.Key, pair.Value);
            }
            _suppressedCameras.Clear();
        }

        private static void RestoreCamera(Camera camera, in SuppressedCameraState state)
        {
            camera.cullingMask = state.CullingMask;
            camera.depthTextureMode = state.DepthTextureMode;
            if (camera.TryGetComponent(out UniversalAdditionalCameraData cameraData))
            {
                cameraData.antialiasing = state.Antialiasing;
                cameraData.renderShadows = state.RenderShadows;
            }
            if (state.DepthOfField)
                state.DepthOfField.mode.value = state.DepthOfFieldMode;
        }
    }
}
