using System.Collections.Generic;
using System.Reflection;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal
{
    /// <summary>
    /// Utility class for Universal Rendering.
    /// </summary>
    public static class UniversalRenderingUtility
    {
        private static class UniversalRenderPassField<TRenderPass> where TRenderPass : ScriptableRenderPass
        {
            private static FieldInfo _fieldInfo;

            public static TRenderPass Get(ScriptableRenderer sr)
            {
                if (sr is not UniversalRenderer universalRenderer) return null;
                if (_fieldInfo == null)
                {
                    _fieldInfo = typeof(UniversalRenderer).GetField($"m_{typeof(TRenderPass).Name.Replace("Render", "")}",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                }
                return _fieldInfo!.GetValue(universalRenderer) as TRenderPass;
            }
        }
        
        private static FieldInfo _activeRenderPassQueueFieldInfo;
        
        private static FieldInfo _postProcessPassFieldInfo;

        private static FieldInfo _postProcessMaterialsFieldInfo;

        /// <summary>
        /// Get UniversalRenderer depth texture that actually written to.
        /// </summary>
        /// <param name="frameData"></param>
        /// <returns></returns>
        public static TextureHandle GetDepthWriteTextureHandle(this ContextContainer frameData)
        {
            var res = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var depthTexture = res.cameraDepthTexture;
            // Reference: DepthNormalOnlyPass, PreZ will output depth to attachment directly.
            if (cameraData.renderer.useDepthPriming
                && (cameraData.renderType == CameraRenderType.Base || cameraData.clearDepth))
            {
                depthTexture = res.cameraDepth;
            }

            return depthTexture;
        }
        
        public static DrawingSettings CreateDrawingSettings(ShaderTagId shaderTagId, ContextContainer frameData, SortingCriteria sortingCriteria)
        {
            UniversalRenderingData universalRenderingData = frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();

            return RenderingUtils.CreateDrawingSettings(shaderTagId, universalRenderingData, cameraData, lightData, sortingCriteria);
        }
              
        public static DrawingSettings CreateDrawingSettings(List<ShaderTagId> shaderTagIdList, ContextContainer frameData, SortingCriteria sortingCriteria)
        {
            UniversalRenderingData universalRenderingData = frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            UniversalLightData lightData = frameData.Get<UniversalLightData>();

            return RenderingUtils.CreateDrawingSettings(shaderTagIdList, universalRenderingData, cameraData, lightData, sortingCriteria);
        }

        /// <summary>
        /// Get UniversalRenderer motion vector render pass.
        /// </summary>
        /// <param name="sr"></param>
        /// <returns></returns>
        internal static MotionVectorRenderPass GetMotionVectorRenderPass(ScriptableRenderer sr)
        {
            return UniversalRenderPassField<MotionVectorRenderPass>.Get(sr);
        }
        
        /// <summary>
        /// Get UniversalRenderer main light shadow caster pass.
        /// </summary>
        /// <param name="camera"></param>
        /// <param name="shadows"></param>
        /// <returns></returns>
        internal static MainLightShadowCasterPass GetMainLightShadowCasterPass(UniversalCameraData camera, UniversalShadowData shadows)
        {
            return camera.renderer is UniversalRenderer renderer ? renderer.GetMainLightShadowPass(camera, shadows) : null;
        }
        
        /// <summary>
        /// Get UniversalRenderer additional lights shadow caster pass.
        /// </summary>
        /// <param name="camera"></param>
        /// <param name="shadows"></param>
        /// <returns></returns>
        internal static AdditionalLightsShadowCasterPass GetAdditionalLightsShadowCasterPass(UniversalCameraData camera, UniversalShadowData shadows)
        {
            return camera.renderer is UniversalRenderer renderer ? renderer.GetAdditionalLightsShadowPass(camera, shadows) : null;
        }

        /// <summary>
        /// Returns if the camera renders to a offscreen depth texture.
        /// </summary>
        /// <param name="cameraData">The camera data for the camera being rendered.</param>
        /// <returns>Returns true if the camera renders to depth without any color buffer. It will return false otherwise.</returns>
        public static bool IsOffscreenDepthTexture(in CameraData cameraData)
        {
            return cameraData.targetTexture != null && cameraData.targetTexture.format == RenderTextureFormat.Depth;
        }
        
        /// <summary>
        /// Get ScriptableRenderer active render pass queue.
        /// </summary>
        /// <param name="sr"></param>
        /// <returns></returns>
        public static List<ScriptableRenderPass> GetActiveRenderPassQueue(ScriptableRenderer sr)
        {
            if (_activeRenderPassQueueFieldInfo == null)
            {
                _activeRenderPassQueueFieldInfo = typeof(ScriptableRenderer).GetField("m_ActiveRenderPassQueue",
                    BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (_activeRenderPassQueueFieldInfo!.GetValue(sr) is not List<ScriptableRenderPass> queue) return null;
            return queue;
        }

        /// <summary>
        /// Get UniversalRenderer rendering mode actual.
        /// </summary>
        /// <param name="sr"></param>
        /// <returns></returns>
        public static RenderingMode GetRenderingModeActual(ScriptableRenderer sr)
        {
            if (sr is not UniversalRenderer universalRenderer) return RenderingMode.Forward;
            return universalRenderer.renderingModeActual;
        }

        /// <summary>
        /// Returns true if contains renderer feature with specified type.
        /// </summary>
        /// <typeparam name="T">Renderer Feature type.</typeparam>
        /// <returns></returns>
        public static bool TryGetRendererFeature<T>(ScriptableRendererData sr, out T rendererFeature)
            where T : ScriptableRendererFeature
        {
            foreach (var target in sr.rendererFeatures)
            {
                if (target is not T feature) continue;
                rendererFeature = feature;
                return true;
            }
            rendererFeature = null;
            return false;
        }

        /// <summary>
        /// Set UniversalAdditionalCameraData temporal AA quality.
        /// </summary>
        /// <param name="additionalCameraData"></param>
        /// <param name="quality"></param>
        public static void SetTemporalAAQuality(UniversalAdditionalCameraData additionalCameraData, int quality)
        {
            additionalCameraData.taaSettings.quality = (TemporalAAQuality)quality;
        }

        /// <summary>
        /// Get the resolved TAA output of the previous frame, if the camera has a valid one.
        /// </summary>
        /// <param name="cameraData"></param>
        /// <param name="history"></param>
        /// <returns></returns>
        public static bool TryGetTemporalAAHistory(UniversalCameraData cameraData, out RTHandle history)
        {
            history = null;
            if (!cameraData.IsTemporalAAEnabled() || cameraData.IsSTPEnabled() || cameraData.taaHistory == null
                || cameraData.taaSettings.resetHistoryFrames != 0)
                return false;

            int eyeIndex = 0;
#if ENABLE_VR && ENABLE_XR_MODULE
            eyeIndex = cameraData.xr.multipassId;
#endif
            int version = cameraData.taaHistory.GetAccumulationVersion(eyeIndex);
            if (version < 0 || version == Time.frameCount)
                return false;

            history = cameraData.taaHistory.GetAccumulationTexture(eyeIndex);
            return history != null && history.rt != null && history.rt.IsCreated();
        }

        /// <summary>
        /// Get the shader used by the renderer's uber post-processing pass.
        /// </summary>
        /// <param name="sr"></param>
        /// <returns></returns>
        public static Shader GetUberPostShader(ScriptableRenderer sr)
        {
            if (sr is not UniversalRenderer universalRenderer) return null;
#if UNITY_6000_4_OR_NEWER
            // URP 17.4 split post-processing into one pass per effect; PostProcess keeps the data they were built from.
            _postProcessPassFieldInfo ??= typeof(UniversalRenderer).GetField("m_PostProcess",
                BindingFlags.Instance | BindingFlags.NonPublic);
            _postProcessMaterialsFieldInfo ??= typeof(PostProcess).GetField("m_Resources",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var postProcess = _postProcessPassFieldInfo?.GetValue(universalRenderer);
            if (postProcess == null) return null;
            var resources = _postProcessMaterialsFieldInfo?.GetValue(postProcess) as PostProcessData;
            return resources ? resources.shaders.uberPostPS : null;
#else
            _postProcessPassFieldInfo ??= typeof(UniversalRenderer).GetField("m_PostProcessPassRenderGraph",
                BindingFlags.Instance | BindingFlags.NonPublic);
            _postProcessMaterialsFieldInfo ??= typeof(PostProcessPassRenderGraph).GetField("m_Materials",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var postProcessPass = _postProcessPassFieldInfo?.GetValue(universalRenderer);
            if (postProcessPass == null) return null;
            var materials = _postProcessMaterialsFieldInfo?.GetValue(postProcessPass) as PostProcessMaterialLibrary;
            return materials?.uber ? materials.uber.shader : null;
#endif
        }

        /// <summary>
        /// Get UniversalRenderPipelineAsset default renderer data.
        /// </summary>
        /// <param name="renderPipelineAsset"></param>
        /// <returns></returns>
        public static ScriptableRendererData GetDefaultRendererData(UniversalRenderPipelineAsset renderPipelineAsset)
        {
            return renderPipelineAsset.m_RendererDataList[renderPipelineAsset.m_DefaultRendererIndex];
        }

        internal static ScriptableRendererData GetRendererData(UniversalRenderPipelineAsset asset, ScriptableRenderer renderer)
        {
            var renderers = asset.renderers;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == renderer)
                    return asset.m_RendererDataList[i];
            }

            return null;
        }

        internal static void ConfigureOffscreenCapture(in CameraData data)
        {
            var camera = data.universalCameraData;
            var descriptor = camera.cameraTargetDescriptor;
            descriptor.width = camera.pixelWidth;
            descriptor.height = camera.pixelHeight;
            descriptor.useDynamicScale = false;
            camera.cameraTargetDescriptor = descriptor;
            camera.scaledWidth = descriptor.width;
            camera.scaledHeight = descriptor.height;
            camera.renderScale = 1f;
            camera.imageScalingMode = ImageScalingMode.None;
            camera.upscalingFilter = ImageUpscalingFilter.Linear;
            if (camera.antialiasing == AntialiasingMode.TemporalAntiAliasing)
                camera.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            camera.SetViewProjectionAndJitterMatrix(camera.GetViewMatrix(), camera.GetProjectionMatrixNoJitter(),
                Matrix4x4.identity);
        }

        /// <summary>
        /// Convert uint to valid rendering layers.
        /// </summary>
        /// <param name="maxValue"></param>
        /// <returns></returns>
        public static uint ToValidRenderingLayers(uint maxValue)
        {
            return RenderingLayerUtils.ToValidRenderingLayers(maxValue);
        }

        public static ContextContainer GetFrameData(this ScriptableRenderer renderer) => renderer?.frameData;
    }
}
