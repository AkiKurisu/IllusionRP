using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using SharedIDs = Illusion.Rendering.VolumetricLighting.VolumetricFogShaderIDs;

namespace Illusion.Rendering.VolumetricLighting
{
    internal sealed class ApplyVolumetricFogPass : ScriptableRenderPass, IDisposable
    {
        private static readonly GlobalKeyword s_VolumetricFogKeyword = GlobalKeyword.Create(IllusionShaderKeywords._ILLUSION_VOLUMETRIC_FOG);

        private readonly IllusionRendererData _rendererData;
        private Material _material;

        private class ApplyFogPassData
        {
            public Material material;
            public TextureHandle exposureTexture;
            public TextureHandle vbuffer;
        }

        public ApplyVolumetricFogPass(IllusionRendererData rendererData)
        {
            _rendererData = rendererData;
            profilingSampler = new ProfilingSampler("Apply Volumetric Fog");
            renderPassEvent = IllusionRenderPassEvent.ApplyVolumetricFogPass;

            Shader shader = rendererData.RuntimeResources.applyVolumetricFogShader;
            if (shader == null)
                shader = Shader.Find(IllusionShaders.ApplyVolumetricFog);
            if (shader != null)
            {
                _material = CoreUtils.CreateEngineMaterial(shader);
                _material.EnableKeyword("_FOG_VOLUMETRIC");
                _material.DisableKeyword("_FOG_ANALYTIC");
            }

            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        public void Dispose()
        {
            CoreUtils.Destroy(_material);
            _material = null;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            if (_material == null)
                return;

            var resourceData = frameData.Get<UniversalResourceData>();
            var fogData = frameData.GetOrCreate<VolumetricFogFrameData>();

            if (!fogData.fogParamsValid || !fogData.volumetricFogEnabled || !fogData.vbuffer.IsValid())
                return;

            var cameraColor = resourceData.activeColorTexture;
            var exposureTexture = renderGraph.ImportTexture(_rendererData.GetExposureTexture());

            using (var builder = renderGraph.AddRasterRenderPass<ApplyFogPassData>("Apply Volumetric Fog", out var passData))
            {
                builder.SetRenderAttachment(cameraColor, 0, AccessFlags.ReadWrite);
                builder.UseTexture(fogData.vbuffer, AccessFlags.Read);
                builder.UseTexture(resourceData.cameraDepthTexture, AccessFlags.Read);
                builder.UseTexture(exposureTexture, AccessFlags.Read);

                passData.material = _material;
                passData.exposureTexture = exposureTexture;
                passData.vbuffer = fogData.vbuffer;

                builder.AllowGlobalStateModification(true);

                builder.SetRenderFunc(static (ApplyFogPassData data, RasterGraphContext context) =>
                {
                    var cmd = context.cmd;
                    data.material.SetTexture(SharedIDs._VBuffer, data.vbuffer);
                    data.material.SetTexture(IllusionShaderProperties._ExposureTexture, data.exposureTexture);

                    Blitter.BlitTexture(cmd, Vector2.one, data.material, 0);
                    cmd.EnableKeyword(s_VolumetricFogKeyword);
                });
            }
        }
    }
}
