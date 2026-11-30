using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using System;
using UnityEngine.Rendering.RenderGraphModule;

namespace Illusion.Rendering.Shadows
{
    public class ContactShadowsPass : ScriptableRenderPass, IDisposable
    {
        private readonly ProfilingSampler _contactShadowMapProfile;

        private readonly ComputeShader _contactShadowComputeShader;

        private readonly int _deferredContactShadowKernel;

        private readonly IllusionRendererData _rendererData;

        public ContactShadowsPass(IllusionRendererData rendererRendererData)
        {
            _rendererData = rendererRendererData;
            renderPassEvent = IllusionRenderPassEvent.ContactShadowsPass;
            _contactShadowMapProfile = new ProfilingSampler("Contact Shadow");
            _contactShadowComputeShader = _rendererData.RuntimeResources.contactShadowsCS;
            _deferredContactShadowKernel = _contactShadowComputeShader.FindKernel("ContactShadowMap");
        }

        private void PrepareTexture(UniversalCameraData cameraData)
        {
            var desc = cameraData.cameraTargetDescriptor;
            desc.enableRandomWrite = true;
            desc.depthBufferBits = 0;
            desc.msaaSamples = 1;
            desc.graphicsFormat = SystemInfo.IsFormatSupported(GraphicsFormat.R8_UNorm, GraphicsFormatUsage.LoadStore)
                ? GraphicsFormat.R8_UNorm
                : GraphicsFormat.R32_SFloat;

            RenderingUtils.ReAllocateHandleIfNeeded(ref _rendererData.ContactShadowsRT, desc, FilterMode.Point, TextureWrapMode.Clamp,
                name: "_ContactShadowMap");
        }

        private void PrepareContactShadowParameters(out Vector4 params1, out Vector4 params2, out Vector4 params3)
        {
            var contactShadows = VolumeManager.instance.stack.GetComponent<ContactShadows>();

            // Convert logical reach and fade controls after Volume blending.
            float contactShadowLength = _rendererData.ScaleWorldDistance(contactShadows.length.value);
            float contactShadowFadeEnd = _rendererData.ScaleWorldDistance(contactShadows.maxDistance.value);
            float contactShadowRange = Mathf.Clamp(
                _rendererData.ScaleWorldDistance(contactShadows.fadeDistance.value), 0.0f, contactShadowFadeEnd);
            float metricEpsilon = _rendererData.ScaleWorldDistance(1e-6f);
            float contactShadowOneOverFadeRange = 1.0f / Mathf.Max(metricEpsilon, contactShadowRange);

            float contactShadowMinDist = Mathf.Min(
                _rendererData.ScaleWorldDistance(contactShadows.minDistance.value), contactShadowFadeEnd);
            float contactShadowFadeIn = Mathf.Clamp(
                _rendererData.ScaleWorldDistance(contactShadows.fadeInDistance.value), metricEpsilon, contactShadowFadeEnd);

            // @IllusionRP: HDRP's distance scale is an inverse-length term, so it must divide by World Scale while ray length multiplies it.
            float distanceScaleFactor = _rendererData.ScaleInverseWorldDistance(contactShadows.distanceScaleFactor.value);
            params1 = new Vector4(contactShadowLength, distanceScaleFactor, contactShadowFadeEnd, contactShadowOneOverFadeRange);
            params2 = new Vector4(0, contactShadowMinDist, contactShadowFadeIn, contactShadows.rayBias.value * 0.01f);
            int sampleCount = contactShadows.sampleCount.value;
            if (_rendererData.IsOffscreenCapture)
                sampleCount = Mathf.Max(sampleCount, 16);
            params3 = new Vector4(sampleCount, contactShadows.thicknessScale.value * 10.0f, Time.renderedFrameCount % 8, 0);
        }
        
        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resource = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var camera = cameraData.camera;

            PrepareTexture(cameraData);
                
            // Prepare parameters
            PrepareContactShadowParameters(out var params1, out var params2, out var params3);

            // Import contact shadow RT
            TextureHandle contactShadowHandle = renderGraph.ImportTexture(_rendererData.ContactShadowsRT);
            TextureHandle depthHandle = resource.cameraDepthTexture;
            if (frameData.Contains<TransparentDepthData>())
            {
                var transparentDepthData = frameData.Get<TransparentDepthData>();
                if (transparentDepthData.PreDepthTexture.IsValid())
                    depthHandle = transparentDepthData.PreDepthTexture;
            }

            using (var builder = renderGraph.AddComputePass<ContactShadowPassData>("Contact Shadow", out var passData, _contactShadowMapProfile))
            {
                passData.ComputeShader = _contactShadowComputeShader;
                passData.Kernel = _deferredContactShadowKernel;
                passData.Params1 = params1;
                passData.Params2 = params2;
                passData.Params3 = params3;
                builder.UseTexture(depthHandle);
                passData.DepthTexture = depthHandle;
                builder.UseTexture(contactShadowHandle, AccessFlags.Write);
                passData.ContactShadowRT = contactShadowHandle;
                passData.DispatchX = Mathf.CeilToInt(camera.pixelWidth / 8.0f);
                passData.DispatchY = Mathf.CeilToInt(camera.pixelHeight / 8.0f);

                builder.AllowPassCulling(false);

                builder.SetRenderFunc(static (ContactShadowPassData data, ComputeGraphContext context) =>
                {
                    context.cmd.SetComputeVectorParam(data.ComputeShader, ShaderIDs._ContactShadowParamsParameters, data.Params1);
                    context.cmd.SetComputeVectorParam(data.ComputeShader, ShaderIDs._ContactShadowParamsParameters2, data.Params2);
                    context.cmd.SetComputeVectorParam(data.ComputeShader, ShaderIDs._ContactShadowParamsParameters3, data.Params3);
                    context.cmd.SetComputeTextureParam(data.ComputeShader, data.Kernel, ShaderIDs._CameraDepthTexture, data.DepthTexture);
                    context.cmd.SetComputeTextureParam(data.ComputeShader, data.Kernel, ShaderIDs._ContactShadowTextureUAV, data.ContactShadowRT);
                    context.cmd.DispatchCompute(data.ComputeShader, data.Kernel, data.DispatchX, data.DispatchY, 1);
                });
            }
        }

        private class ContactShadowPassData
        {
            public ComputeShader ComputeShader;
            public int Kernel;
            public Vector4 Params1;
            public Vector4 Params2;
            public Vector4 Params3;
            public TextureHandle DepthTexture;
            public TextureHandle ContactShadowRT;
            public int DispatchX;
            public int DispatchY;
        }

        public void Dispose()
        {
            // pass
        }

        private static class ShaderIDs
        {
            public static readonly int _ContactShadowParamsParameters = MemberNameHelpers.ShaderPropertyID();

            public static readonly int _ContactShadowParamsParameters2 = MemberNameHelpers.ShaderPropertyID();

            public static readonly int _ContactShadowParamsParameters3 = MemberNameHelpers.ShaderPropertyID();

            public static readonly int _CameraDepthTexture = MemberNameHelpers.ShaderPropertyID();

            public static readonly int _ContactShadowTextureUAV = MemberNameHelpers.ShaderPropertyID();
        }
    }
}
