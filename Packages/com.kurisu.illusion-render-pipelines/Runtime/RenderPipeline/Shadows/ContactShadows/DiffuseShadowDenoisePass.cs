using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering.Shadows
{
    /// <summary>
    /// DiffuseShadowDenoiser pass for Main Directional Light Shadow.
    /// </summary>
    public class DiffuseShadowDenoisePass : ScriptableRenderPass, IDisposable
    {
        // The denoiser instance
        private readonly DiffuseShadowDenoiser _denoiser;

        // Camera parameters
        private int _texWidth;

        private int _texHeight;

        private int _viewCount;

        // Evaluation parameters
        private float _lightAngle;

        private float _cameraFov;

        private int _kernelSize;

        // Other parameters
        private RTHandle _depthStencilBuffer;

        private RTHandle _normalBuffer;

        private GraphicsFormat _denoiseFormat;

        private readonly ProfilingSampler _profilingSampler;

        private readonly IllusionRendererData _rendererData;

        public DiffuseShadowDenoisePass(IllusionRendererData rendererData)
        {
            _rendererData = rendererData;
            renderPassEvent = IllusionRenderPassEvent.DiffuseShadowDenoisePass;
            _profilingSampler = new ProfilingSampler("Diffuse Shadow Denoise");
            _denoiser = new DiffuseShadowDenoiser(_rendererData.RuntimeResources.diffuseShadowDenoiserCS, contactShadows: true);
            ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
        }

        private void PrepareTextures(UniversalCameraData cameraData)
        {
            _denoiseFormat = SystemInfo.IsFormatSupported(GraphicsFormat.R8_UNorm, GraphicsFormatUsage.LoadStore)
                ? GraphicsFormat.R8_UNorm
                : GraphicsFormat.R16_SFloat;

            var desc = cameraData.cameraTargetDescriptor;
            desc.enableRandomWrite = true;
            desc.depthBufferBits = 0;
            desc.msaaSamples = 1;
            desc.graphicsFormat = _denoiseFormat;

            RenderingUtils.ReAllocateHandleIfNeeded(ref _rendererData.ContactShadowsDenoisedRT, desc, name: "Denoised Buffer");
        }

        private void PrepareDenoiseParameters(UniversalCameraData cameraData)
        {
            var camera = cameraData.camera;
            var contactShadows = VolumeManager.instance.stack.GetComponent<ContactShadows>();

            _cameraFov = camera.fieldOfView * Mathf.PI / 180.0f;
            const float angularDiameter = 2.5f;
            _lightAngle = angularDiameter * Mathf.PI / 180.0f;
            _kernelSize = contactShadows.filterSizeTraced.value;

            int actualWidth = cameraData.cameraTargetDescriptor.width;
            int actualHeight = cameraData.cameraTargetDescriptor.height;
            _texWidth = actualWidth;
            _texHeight = actualHeight;
            _viewCount = 1;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (!_rendererData.ContactShadowsSampling) return;
            
            var resource = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            PrepareTextures(cameraData);
            PrepareDenoiseParameters(cameraData);

            TextureHandle depthHandle = resource.cameraDepthTexture;
            if (frameData.Contains<TransparentDepthData>())
            {
                var transparentDepthData = frameData.Get<TransparentDepthData>();
                if (transparentDepthData.PreDepthTexture.IsValid())
                    depthHandle = transparentDepthData.PreDepthTexture;
            }
            TextureHandle normalHandle = resource.cameraNormalsTexture;

            TextureHandle noisyHandle = renderGraph.ImportTexture(_rendererData.ContactShadowsRT);
            TextureHandle denoisedHandle = renderGraph.ImportTexture(_rendererData.ContactShadowsDenoisedRT);
            TextureHandle intermediateHandle = renderGraph.CreateTexture(new TextureDesc(_texWidth, _texHeight)
            {
                colorFormat = _denoiseFormat,
                enableRandomWrite = true,
                name = "Contact Shadow Denoise Intermediate"
            });

            _denoiser.DenoiseBuffer(renderGraph,
                depthHandle, normalHandle, 
                noisyHandle, intermediateHandle, denoisedHandle,
                _texWidth, _texHeight, _viewCount,
                _lightAngle, _cameraFov, _kernelSize,
                _profilingSampler);
        }

        public void Dispose()
        {
        }
    }
}