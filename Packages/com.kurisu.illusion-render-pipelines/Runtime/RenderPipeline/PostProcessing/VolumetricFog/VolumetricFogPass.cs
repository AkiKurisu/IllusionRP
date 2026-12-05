// Modified from https://github.com/CristianQiu/Unity-URP-Volumetric-Light
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Collections;
using UnityEngine.Rendering.RenderGraphModule;
using Illusion.Rendering.PRTGI;

namespace Illusion.Rendering.PostProcessing
{
	/// <summary>
	/// The volumetric fog render pass.
	/// </summary>
	public sealed class VolumetricFogPass : ScriptableRenderPass, IDisposable
	{
		/// <summary>
		/// PassData for downsample depth pass.
		/// </summary>
		private class DownsampleDepthPassData
		{
			public Material DownsampleDepthMaterial;
			public int PassIndex;
		}

		/// <summary>
		/// PassData for raymarch pass.
		/// </summary>
		private class RaymarchPassData
		{
			public PRTShaderBindings ProbeVolumes;
			public bool UseComputeShader;
			// Fragment shader path
			public Material VolumetricFogMaterial;
			public int PassIndex;
			// Compute shader path
			public ComputeShader RaymarchCS;
			public int RaymarchKernel;
			public int Width;
			public int Height;
			public int ViewCount;
			// Common
			public TextureHandle DownsampledDepthTexture;
			public TextureHandle ExposureTexture;
			public TextureHandle OutputTexture;
			public UniversalLightData LightData;
			public VolumetricLightManager VolumetricLightManager;
			public VolumetricFog VolumeSettings;
			public IllusionRendererData RendererData;
		}

		/// <summary>
		/// PassData for blur pass.
		/// </summary>
		private class BlurPassData
		{
			public bool UseComputeShader;
			public int BlurIterations;
			// Fragment shader path
			public Material VolumetricFogMaterial;
			public int HorizontalBlurPassIndex;
			public int VerticalBlurPassIndex;
			// Compute shader path
			public ComputeShader BlurCS;
			public int BlurKernel;
			public int Width;
			public int Height;
			// Common
			public TextureHandle InputTexture;
			public TextureHandle TempBlurTexture;
			public TextureHandle DownsampledDepthTexture;
		}

		/// <summary>
		/// PassData for upsample pass.
		/// </summary>
		private class UpsamplePassData
		{
			public bool UseComputeShader;
			// Fragment shader path
			public Material VolumetricFogMaterial;
			public int PassIndex;
			// Compute shader path
			public ComputeShader UpsampleCS;
			public int UpsampleKernel;
			public ShaderVariablesBilateralUpsample UpsampleVariables;
			public int Width;
			public int Height;
			public int ViewCount;
			// Common
			public TextureHandle VolumetricFogTexture;
			public TextureHandle CameraColorTexture;
			public TextureHandle DownsampledDepthTexture;
			public TextureHandle CameraDepthTexture;
			public TextureHandle OutputTexture;
		}

		/// <summary>
		/// PassData for composite pass.
		/// </summary>
		private class CompositePassData
		{
			public TextureHandle SourceTexture;
		}
	
		private const string DownsampledCameraDepthRTName = "_DownsampledCameraDepth";
		private const string VolumetricFogRenderRTName = "_VolumetricFog";
		private const string VolumetricFogBlurRTName = "_VolumetricFogBlur";
		private const string VolumetricFogUpsampleCompositionRTName = "_VolumetricFogUpsampleComposition";

		private static readonly float[] Anisotropies = new float[UniversalRenderPipeline.maxVisibleAdditionalLights];
		private static readonly float[] Scatterings = new float[UniversalRenderPipeline.maxVisibleAdditionalLights];
		private static readonly float[] RadiiSq = new float[UniversalRenderPipeline.maxVisibleAdditionalLights];

		private int _downsampleDepthPassIndex;
		private int _volumetricFogRenderPassIndex;
		private int _volumetricFogHorizontalBlurPassIndex;
		private int _volumetricFogVerticalBlurPassIndex;
		private int _volumetricFogDepthAwareUpsampleCompositionPassIndex;

		private readonly LazyMaterial _downsampleDepthMaterial = new(IllusionShaders.DownsampleDepth);
		private readonly LazyMaterial _volumetricFogMaterial = new(IllusionShaders.VolumetricFog);

		private readonly ComputeShader _volumetricFogRaymarchCS;
		private readonly int _volumetricFogRaymarchKernel;

		private readonly ComputeShader _volumetricFogBlurCS;
		private readonly int _volumetricFogBlurKernel;
		
		private readonly ComputeShader _bilateralUpsampleCS;
		private readonly int _bilateralUpSampleColorKernel;

		private RTHandle _downsampledCameraDepthRTHandle;
		private RTHandle _volumetricFogRenderRTHandle;
		private RTHandle _volumetricFogBlurRTHandle;
		private RTHandle _volumetricFogUpsampleCompositionRTHandle;

		private bool _upsampleInCS;
		private bool _raymarchInCS;
		private bool _blurInCS;

		private int _rtWidth;
		private int _rtHeight;
		private ShadingRateFragmentSize _shadingRateFragmentSize;

		private ShaderVariablesBilateralUpsample _shaderVariablesBilateralUpsampleCB;

		private readonly IllusionRendererData _rendererData;

		private VolumetricLightManager _volumetricLightManager;

		/// <summary>
		/// Constructor.
		/// </summary>
		/// <param name="rendererData"></param>
		public VolumetricFogPass(IllusionRendererData rendererData)
		{
			_rendererData = rendererData;
			profilingSampler = new ProfilingSampler("Volumetric Fog");
			renderPassEvent = IllusionRenderPassEvent.VolumetricFogPass;
			_bilateralUpsampleCS = rendererData.RuntimeResources.volumetricFogUpsampleCS;
			_bilateralUpSampleColorKernel = _bilateralUpsampleCS.FindKernel("VolumetricFogBilateralUpSample");
			_volumetricFogRaymarchCS = rendererData.RuntimeResources.volumetricFogRaymarchCS;
			_volumetricFogRaymarchKernel = _volumetricFogRaymarchCS.FindKernel("VolumetricFogRaymarch");
			_volumetricFogBlurCS = rendererData.RuntimeResources.volumetricFogBlurCS;
			_volumetricFogBlurKernel = _volumetricFogBlurCS.FindKernel("VolumetricFogBlur");
			InitializePassesIndices();
			ConfigureInput(ScriptableRenderPassInput.Depth);
		}

		/// <summary>
		/// Initializes the passes indices.
		/// </summary>
		private void InitializePassesIndices()
		{
			_downsampleDepthPassIndex = _downsampleDepthMaterial.Value.FindPass("DownsampleDepth");
			_volumetricFogRenderPassIndex = _volumetricFogMaterial.Value.FindPass("VolumetricFogRender");
			_volumetricFogHorizontalBlurPassIndex = _volumetricFogMaterial.Value.FindPass("VolumetricFogHorizontalBlur");
			_volumetricFogVerticalBlurPassIndex = _volumetricFogMaterial.Value.FindPass("VolumetricFogVerticalBlur");
			_volumetricFogDepthAwareUpsampleCompositionPassIndex = _volumetricFogMaterial.Value.FindPass("VolumetricFogDepthAwareUpsampleComposition");
		}
		
		public void Setup(VolumetricLightManager volumetricLightManager)
		{
			_volumetricLightManager = volumetricLightManager;
		}

		/// <summary>
		/// Prepares volumetric fog data from rendering data.
		/// </summary>
		/// <param name="cameraData"></param>
		/// <param name="volume"></param>
		private void PrepareVolumetricFogData(UniversalCameraData cameraData, VolumetricFog volume)
		{
			_shadingRateFragmentSize = volume.shadingRate.value;
			_raymarchInCS = _rendererData.PreferComputeShader && _shadingRateFragmentSize == ShadingRateFragmentSize.FragmentSize1x1;
			_blurInCS = _rendererData.PreferComputeShader;
			// URP SMAA copies the source color's random-write flag to its stencil target.
			_upsampleInCS = _rendererData.PreferComputeShader &&
				cameraData.antialiasing != AntialiasingMode.SubpixelMorphologicalAntiAliasing;

			var descriptor = cameraData.cameraTargetDescriptor;
			_rtWidth = descriptor.width;
			_rtHeight = descriptor.height;

			// Prepare bilateral upsample constants
			_shaderVariablesBilateralUpsampleCB._HalfScreenSize = new Vector4((float)_rtWidth / 2, (float)_rtHeight / 2, 
				1.0f / (_rtWidth * 0.5f), 1.0f / (_rtHeight * 0.5f));
			unsafe
			{
				for (int i = 0; i < 16; ++i)
					_shaderVariablesBilateralUpsampleCB._DistanceBasedWeights[i] = BilateralUpsample.distanceBasedWeights_2x2[i];

				for (int i = 0; i < 32; ++i)
					_shaderVariablesBilateralUpsampleCB._TapOffsets[i] = BilateralUpsample.tapOffsets_2x2[i];
			}
		}

		/// <summary>
		/// Updates the volumetric fog material parameters.
		/// </summary>
		/// <param name="volumetricFogMaterial"></param>
		/// <param name="mainLightIndex"></param>
		/// <param name="additionalLightsCount"></param>
		/// <param name="visibleLights"></param>
		private void UpdateVolumetricFogMaterialParameters(Material volumetricFogMaterial,
			int mainLightIndex, int additionalLightsCount,
			NativeArray<VisibleLight> visibleLights)
		{
			VolumetricFog fogVolume = VolumeManager.instance.stack.GetComponent<VolumetricFog>();

			bool enableMainLightContribution = fogVolume.enableMainLightContribution.value &&
											   fogVolume.scattering.value > 0.0f && mainLightIndex > -1;
			bool enableAdditionalLightsContribution =
				fogVolume.enableAdditionalLightsContribution.value && additionalLightsCount > 0;
			
			bool enableProbeVolumeContribution = fogVolume.enableProbeVolumeContribution.value 
										&& fogVolume.probeVolumeContributionWeight.value > 0.0f
										&&  _rendererData.SampleProbeVolumes;
			if (enableProbeVolumeContribution)
				volumetricFogMaterial.EnableKeyword("_PROBE_VOLUME_CONTRIBUTION_ENABLED");
			else
				volumetricFogMaterial.DisableKeyword("_PROBE_VOLUME_CONTRIBUTION_ENABLED");

			if (enableMainLightContribution)
				volumetricFogMaterial.DisableKeyword("_MAIN_LIGHT_CONTRIBUTION_DISABLED");
			else
				volumetricFogMaterial.EnableKeyword("_MAIN_LIGHT_CONTRIBUTION_DISABLED");

			if (enableAdditionalLightsContribution)
				volumetricFogMaterial.DisableKeyword("_ADDITIONAL_LIGHTS_CONTRIBUTION_DISABLED");
			else
				volumetricFogMaterial.EnableKeyword("_ADDITIONAL_LIGHTS_CONTRIBUTION_DISABLED");

			UpdateLightsParameters(volumetricFogMaterial, _rendererData,
				fogVolume, enableMainLightContribution,
				enableAdditionalLightsContribution, mainLightIndex, visibleLights);

			volumetricFogMaterial.SetInteger(ShaderIDs.FrameCountId, Time.renderedFrameCount % 64);
			volumetricFogMaterial.SetInteger(ShaderIDs.CustomAdditionalLightsCountId, additionalLightsCount);
			// Fog reach and vertical bounds are logical world distances converted after Volume blending.
			volumetricFogMaterial.SetFloat(ShaderIDs.DistanceId, _rendererData.ScaleWorldDistance(fogVolume.distance.value));
			volumetricFogMaterial.SetFloat(ShaderIDs.BaseHeightId, _rendererData.ScaleWorldDistance(fogVolume.baseHeight.value));
			volumetricFogMaterial.SetFloat(ShaderIDs.MaximumHeightId, _rendererData.ScaleWorldDistance(fogVolume.maximumHeight.value));
			volumetricFogMaterial.SetFloat(ShaderIDs.GroundHeightId,
				(fogVolume.enableGround.overrideState && fogVolume.enableGround.value)
					? _rendererData.ScaleWorldDistance(fogVolume.groundHeight.value)
					: float.MinValue);
			volumetricFogMaterial.SetFloat(ShaderIDs.DensityId, fogVolume.density.value);
			// Derive absorption after scaling the logical attenuation distance.
			volumetricFogMaterial.SetFloat(ShaderIDs.AbsortionId,
				1.0f / _rendererData.ScaleWorldDistance(fogVolume.attenuationDistance.value));
			volumetricFogMaterial.SetFloat(ShaderIDs.ProbeVolumeContributionWeigthId, fogVolume.enableProbeVolumeContribution.value ? fogVolume.probeVolumeContributionWeight.value : 0.0f);
			volumetricFogMaterial.SetColor(ShaderIDs.TintId, fogVolume.tint.value);
			volumetricFogMaterial.SetInteger(ShaderIDs.MaxStepsId, fogVolume.maxSteps.value);
			volumetricFogMaterial.SetFloat(ShaderIDs.TransmittanceThresholdId, fogVolume.transmittanceThreshold.value);
		}

		/// <summary>
		/// Updates the volumetric fog compute shader parameters.
		/// </summary>
		/// <param name="cmd"></param>
		/// <param name="volumetricFogCS"></param>
		/// <param name="rendererData"></param>
		/// <param name="mainLightIndex"></param>
		/// <param name="additionalLightsCount"></param>
		/// <param name="visibleLights"></param>
		private static void UpdateVolumetricFogComputeShaderParameters(ComputeCommandBuffer cmd,
			ComputeShader volumetricFogCS, IllusionRendererData rendererData,
			int mainLightIndex, int additionalLightsCount,
			NativeArray<VisibleLight> visibleLights)
		{
			VolumetricFog fogVolume = VolumeManager.instance.stack.GetComponent<VolumetricFog>();

			bool enableMainLightContribution = fogVolume.enableMainLightContribution.value &&
											   fogVolume.scattering.value > 0.0f && mainLightIndex > -1;
			bool enableAdditionalLightsContribution =
				fogVolume.enableAdditionalLightsContribution.value && additionalLightsCount > 0;

			// Set compute shader keywords
			if (enableMainLightContribution)
				volumetricFogCS.DisableKeyword("_MAIN_LIGHT_CONTRIBUTION_DISABLED");
			else
				volumetricFogCS.EnableKeyword("_MAIN_LIGHT_CONTRIBUTION_DISABLED");

			if (enableAdditionalLightsContribution)
				volumetricFogCS.DisableKeyword("_ADDITIONAL_LIGHTS_CONTRIBUTION_DISABLED");
			else
				volumetricFogCS.EnableKeyword("_ADDITIONAL_LIGHTS_CONTRIBUTION_DISABLED");
			
			bool enableProbeVolumeContribution = fogVolume.enableProbeVolumeContribution.value 
										&& fogVolume.probeVolumeContributionWeight.value > 0.0f
										&&  rendererData.SampleProbeVolumes;
			if (enableProbeVolumeContribution)
				volumetricFogCS.EnableKeyword("_PROBE_VOLUME_CONTRIBUTION_ENABLED");
			else
				volumetricFogCS.DisableKeyword("_PROBE_VOLUME_CONTRIBUTION_ENABLED");

			UpdateLightsParametersCS(cmd, volumetricFogCS, rendererData,
				fogVolume, enableMainLightContribution,
				enableAdditionalLightsContribution, mainLightIndex, visibleLights);

			// Set compute shader parameters
			cmd.SetComputeIntParam(volumetricFogCS, ShaderIDs.FrameCountId, Time.renderedFrameCount % 64);
			cmd.SetComputeIntParam(volumetricFogCS, ShaderIDs.CustomAdditionalLightsCountId, additionalLightsCount);
			// Compute fog uses the same scaled bounds as the raster path.
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.DistanceId, rendererData.ScaleWorldDistance(fogVolume.distance.value));
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.BaseHeightId, rendererData.ScaleWorldDistance(fogVolume.baseHeight.value));
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.MaximumHeightId, rendererData.ScaleWorldDistance(fogVolume.maximumHeight.value));
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.GroundHeightId,
				(fogVolume.enableGround.overrideState && fogVolume.enableGround.value)
					? rendererData.ScaleWorldDistance(fogVolume.groundHeight.value)
					: float.MinValue);
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.DensityId, fogVolume.density.value);
			// Derive absorption after scaling the logical attenuation distance.
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.AbsortionId,
				1.0f / rendererData.ScaleWorldDistance(fogVolume.attenuationDistance.value));
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.ProbeVolumeContributionWeigthId, fogVolume.enableProbeVolumeContribution.value ? fogVolume.probeVolumeContributionWeight.value : 0.0f);
			cmd.SetComputeVectorParam(volumetricFogCS, ShaderIDs.TintId, fogVolume.tint.value);
			cmd.SetComputeIntParam(volumetricFogCS, ShaderIDs.MaxStepsId, fogVolume.maxSteps.value);
			cmd.SetComputeFloatParam(volumetricFogCS, ShaderIDs.TransmittanceThresholdId, fogVolume.transmittanceThreshold.value);
		}

		/// <summary>
		/// Updates the lights parameters from the material.
		/// </summary>
		/// <param name="volumetricFogMaterial"></param>
		/// <param name="fogVolume"></param>
		/// <param name="enableMainLightContribution"></param>
		/// <param name="enableAdditionalLightsContribution"></param>
		/// <param name="mainLightIndex"></param>
		/// <param name="visibleLights"></param>
		private static void UpdateLightsParameters(Material volumetricFogMaterial, IllusionRendererData rendererData,
			VolumetricFog fogVolume,
			bool enableMainLightContribution, bool enableAdditionalLightsContribution,
			int mainLightIndex, NativeArray<VisibleLight> visibleLights)
		{
			if (enableMainLightContribution)
			{
				Anisotropies[visibleLights.Length - 1] = fogVolume.anisotropy.value;
				Scatterings[visibleLights.Length - 1] = fogVolume.scattering.value;
			}

			if (enableAdditionalLightsContribution)
			{
				int additionalLightIndex = 0;

				for (int i = 0; i < visibleLights.Length; ++i)
				{
					if (i == mainLightIndex)
						continue;

					float anisotropy = 0.0f;
					float scattering = 0.0f;
					float radius = 0.0f;

					if (VolumetricLightManager.TryGetVolumetricAdditionalLight(visibleLights[i].light, out var volumetricLight))
					{
						if (volumetricLight.gameObject.activeInHierarchy && volumetricLight.enabled)
						{
							anisotropy = volumetricLight.Anisotropy;
							scattering = volumetricLight.Scattering;
							// Convert the logical falloff radius before squaring it.
							radius = rendererData.ScaleWorldDistance(volumetricLight.Radius);
						}
					}

					Anisotropies[additionalLightIndex] = anisotropy;
					Scatterings[additionalLightIndex] = scattering;
					RadiiSq[additionalLightIndex++] = radius * radius;
				}
			}

			if (enableMainLightContribution || enableAdditionalLightsContribution)
			{
				volumetricFogMaterial.SetFloatArray(ShaderIDs.AnisotropiesArrayId, Anisotropies);
				volumetricFogMaterial.SetFloatArray(ShaderIDs.ScatteringsArrayId, Scatterings);
				volumetricFogMaterial.SetFloatArray(ShaderIDs.RadiiSqArrayId, RadiiSq);
			}
		}

		/// <summary>
		/// Updates the lights parameters for compute shader.
		/// </summary>
		/// <param name="cmd"></param>
		/// <param name="volumetricFogCS"></param>
		/// <param name="fogVolume"></param>
		/// <param name="enableMainLightContribution"></param>
		/// <param name="enableAdditionalLightsContribution"></param>
		/// <param name="mainLightIndex"></param>
		/// <param name="visibleLights"></param>
		private static void UpdateLightsParametersCS(ComputeCommandBuffer cmd, ComputeShader volumetricFogCS,
			IllusionRendererData rendererData, VolumetricFog fogVolume,
			bool enableMainLightContribution,
			bool enableAdditionalLightsContribution,
			int mainLightIndex, NativeArray<VisibleLight> visibleLights)
		{
			for (int i = 0; i < UniversalRenderPipeline.maxVisibleAdditionalLights; ++i)
			{
				Anisotropies[i] = Scatterings[i] = RadiiSq[i] = 0;
			}

			if (enableMainLightContribution)
			{
				Anisotropies[visibleLights.Length - 1] = fogVolume.anisotropy.value;
				Scatterings[visibleLights.Length - 1] = fogVolume.scattering.value;
			}

			if (enableAdditionalLightsContribution)
			{
				int additionalLightIndex = 0;

				for (int i = 0; i < visibleLights.Length; ++i)
				{
					if (i == mainLightIndex)
						continue;

					float anisotropy = 0.0f;
					float scattering = 0.0f;
					float radius = 0.0f;

					if (VolumetricLightManager.TryGetVolumetricAdditionalLight(visibleLights[i].light, out var volumetricLight))
					{
						if (volumetricLight.gameObject.activeInHierarchy && volumetricLight.enabled)
						{
							anisotropy = volumetricLight.Anisotropy;
							scattering = volumetricLight.Scattering;
							// Match the scaled falloff radius used by the raster path.
							radius = rendererData.ScaleWorldDistance(volumetricLight.Radius);
						}
					}

					Anisotropies[additionalLightIndex] = anisotropy;
					Scatterings[additionalLightIndex] = scattering;
					RadiiSq[additionalLightIndex++] = radius * radius;
				}
			}

			// Always push buffer in CS
			cmd.SetComputeFloatParams(volumetricFogCS, ShaderIDs.AnisotropiesArrayId, Anisotropies);
			cmd.SetComputeFloatParams(volumetricFogCS, ShaderIDs.ScatteringsArrayId, Scatterings);
			cmd.SetComputeFloatParams(volumetricFogCS, ShaderIDs.RadiiSqArrayId, RadiiSq);
		}


		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
		{
			// Early exit if fog is not active
			var fogVolume = VolumeManager.instance.stack.GetComponent<VolumetricFog>();
			if (!fogVolume || !fogVolume.IsActive())
				return;

			var resource = frameData.Get<UniversalResourceData>();
			var cameraData = frameData.Get<UniversalCameraData>();
			// Prepare data
			PrepareVolumetricFogData(cameraData, fogVolume);
			
			// Get input textures from frame resources
			TextureHandle cameraDepthTexture = resource.cameraDepthTexture;
			TextureHandle cameraColorTexture = resource.activeColorTexture;

			// Import external RTHandles
			TextureHandle exposureTexture = renderGraph.ImportTexture(_rendererData.GetExposureTexture());

			// Get shadow textures if available
			TextureHandle mainShadowsTexture = resource.mainShadowsTexture;
			TextureHandle additionalShadowsTexture = resource.additionalShadowsTexture;

			// Execute sub-passes in sequence
			var downsampledDepth = RenderDownsampleDepthPass(renderGraph, cameraDepthTexture);
			var volumetricFogTexture = RenderRaymarchPass(renderGraph, downsampledDepth, exposureTexture,
				mainShadowsTexture, additionalShadowsTexture, frameData);
			volumetricFogTexture = RenderBlurPass(renderGraph, volumetricFogTexture, downsampledDepth);
			var upsampledTexture = RenderUpsamplePass(renderGraph, volumetricFogTexture, downsampledDepth,
				cameraColorTexture, cameraDepthTexture);

			resource.cameraColor = upsampledTexture;
		}

		/// <summary>
		/// Renders the downsample depth pass.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="cameraDepthTexture"></param>
		/// <returns></returns>
		private TextureHandle RenderDownsampleDepthPass(RenderGraph renderGraph, TextureHandle cameraDepthTexture)
		{
			using (var builder = renderGraph.AddRasterRenderPass<DownsampleDepthPassData>("Volumetric Fog Downsample Depth", out var passData))
			{
				// Create downsampled depth texture
				var desc = new TextureDesc(_rtWidth / 2, _rtHeight / 2)
				{
					colorFormat = GraphicsFormat.R32_SFloat,
					name = DownsampledCameraDepthRTName
				};
				var downsampledDepth = renderGraph.CreateTexture(desc);

				passData.DownsampleDepthMaterial = _downsampleDepthMaterial.Value;
				passData.PassIndex = _downsampleDepthPassIndex;

				builder.SetRenderAttachment(downsampledDepth, 0);
				builder.UseTexture(cameraDepthTexture);
				builder.AllowPassCulling(false);

				builder.SetRenderFunc(static (DownsampleDepthPassData data, RasterGraphContext context) =>
				{
					Blitter.BlitTexture(context.cmd, Vector2.one, data.DownsampleDepthMaterial, data.PassIndex);
				});

				return downsampledDepth;
			}
		}

		/// <summary>
		/// Renders the raymarch pass (chooses between compute and fragment shader).
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="downsampledDepth"></param>
		/// <param name="exposureTexture"></param>
		/// <param name="mainShadowsTexture"></param>
		/// <param name="additionalShadowsTexture"></param>
		/// <param name="frameData"></param>
		/// <returns></returns>
		private TextureHandle RenderRaymarchPass(RenderGraph renderGraph, TextureHandle downsampledDepth,
			TextureHandle exposureTexture, TextureHandle mainShadowsTexture, TextureHandle additionalShadowsTexture,
			ContextContainer frameData)
		{
			if (_raymarchInCS)
				return RenderRaymarchComputePass(renderGraph, downsampledDepth, exposureTexture,
					mainShadowsTexture, additionalShadowsTexture, frameData);
			return RenderRaymarchFragmentPass(renderGraph, downsampledDepth, mainShadowsTexture,
				additionalShadowsTexture, frameData);
		}

		/// <summary>
		/// Renders the raymarch pass using compute shader.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="downsampledDepth"></param>
		/// <param name="exposureTexture"></param>
		/// <param name="mainShadowsTexture"></param>
		/// <param name="additionalShadowsTexture"></param>
		/// <param name="frameData"></param>
		/// <returns></returns>
		private TextureHandle RenderRaymarchComputePass(RenderGraph renderGraph, TextureHandle downsampledDepth,
			TextureHandle exposureTexture, TextureHandle mainShadowsTexture, TextureHandle additionalShadowsTexture,
			ContextContainer frameData)
		{
			var lightData = frameData.Get<UniversalLightData>();
			using (var builder = renderGraph.AddComputePass<RaymarchPassData>("Volumetric Fog Raymarch (Compute)", out var passData))
			{
				// Create output texture
				var desc = new TextureDesc(_rtWidth / 2, _rtHeight / 2)
				{
					colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
					enableRandomWrite = true,
					name = VolumetricFogRenderRTName
				};
				var outputTexture = renderGraph.CreateTexture(desc);

				passData.UseComputeShader = true;
				passData.RaymarchCS = _volumetricFogRaymarchCS;
				passData.RaymarchKernel = _volumetricFogRaymarchKernel;
				passData.Width = _rtWidth / 2;
				passData.Height = _rtHeight / 2;
				passData.ViewCount = IllusionRendererData.MaxViewCount;
				builder.UseTexture(downsampledDepth);
				passData.DownsampledDepthTexture = downsampledDepth;
				builder.UseTexture(exposureTexture);
				passData.ExposureTexture = exposureTexture;
				builder.UseTexture(outputTexture, AccessFlags.Write);
				passData.OutputTexture = outputTexture;
				passData.LightData = lightData;
				passData.VolumetricLightManager = _volumetricLightManager;
				passData.VolumeSettings = VolumeManager.instance.stack.GetComponent<VolumetricFog>();
				passData.RendererData = _rendererData;
				passData.ProbeVolumes = frameData.Get<PRTShaderResources>().Bindings;
				passData.ProbeVolumes.DeclareReads(builder);

				if (mainShadowsTexture.IsValid())
					builder.UseTexture(mainShadowsTexture);
				if (additionalShadowsTexture.IsValid())
					builder.UseTexture(additionalShadowsTexture);

				builder.AllowPassCulling(false);
				builder.AllowGlobalStateModification(true);

				builder.SetRenderFunc(static (RaymarchPassData data, ComputeGraphContext context) =>
				{
					UpdateVolumetricFogComputeShaderParameters(context.cmd,
						data.RaymarchCS, data.RendererData, data.LightData.mainLightIndex, data.LightData.additionalLightsCount,
						data.LightData.visibleLights);
					data.ProbeVolumes.Bind(context.cmd, data.RaymarchCS, data.RaymarchKernel);

					context.cmd.SetComputeTextureParam(data.RaymarchCS, data.RaymarchKernel,
						ShaderIDs._DownsampledCameraDepthTexture, data.DownsampledDepthTexture);
					context.cmd.SetComputeTextureParam(data.RaymarchCS, data.RaymarchKernel,
						IllusionShaderProperties._ExposureTexture, data.ExposureTexture);
					context.cmd.SetComputeTextureParam(data.RaymarchCS, data.RaymarchKernel,
						ShaderIDs._VolumetricFogOutput, data.OutputTexture);

					int groupsX = IllusionRenderingUtils.DivRoundUp(data.Width, 8);
					int groupsY = IllusionRenderingUtils.DivRoundUp(data.Height, 8);
					context.cmd.DispatchCompute(data.RaymarchCS, data.RaymarchKernel, groupsX, groupsY, data.ViewCount);
				});

				return outputTexture;
			}
		}

		/// <summary>
		/// Renders the raymarch pass using fragment shader.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="downsampledDepth"></param>
		/// <param name="mainShadowsTexture"></param>
		/// <param name="additionalShadowsTexture"></param>
		/// <param name="frameData"></param>
		/// <returns></returns>
		private TextureHandle RenderRaymarchFragmentPass(RenderGraph renderGraph, TextureHandle downsampledDepth,
			TextureHandle mainShadowsTexture, TextureHandle additionalShadowsTexture, ContextContainer frameData)
		{
			var lightData = frameData.Get<UniversalLightData>();
			using (var builder = renderGraph.AddRasterRenderPass<RaymarchPassData>("Volumetric Fog Raymarch (Raster)", out var passData))
			{
				// Create output texture
				var desc = new TextureDesc(_rtWidth / 2, _rtHeight / 2)
				{
					colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
					name = VolumetricFogRenderRTName
				};
				var outputTexture = renderGraph.CreateTexture(desc);

				passData.UseComputeShader = false;
				passData.ProbeVolumes = frameData.Get<PRTShaderResources>().Bindings;
				passData.ProbeVolumes.DeclareReads(builder);
				passData.VolumetricFogMaterial = _volumetricFogMaterial.Value;
				passData.PassIndex = _volumetricFogRenderPassIndex;
				builder.UseTexture(downsampledDepth);
				passData.DownsampledDepthTexture = downsampledDepth;
				builder.SetRenderAttachment(outputTexture, 0);
				passData.OutputTexture = outputTexture;
				passData.LightData = lightData;
				passData.VolumetricLightManager = _volumetricLightManager;

				if (mainShadowsTexture.IsValid())
					builder.UseTexture(mainShadowsTexture);
				if (additionalShadowsTexture.IsValid())
					builder.UseTexture(additionalShadowsTexture);

				builder.AllowPassCulling(false);
				builder.AllowGlobalStateModification(true);
				
				builder.SetShadingRateFragmentSize(_shadingRateFragmentSize);
				builder.SetShadingRateCombiner(ShadingRateCombinerStage.Fragment, ShadingRateCombiner.Override);

				builder.SetRenderFunc((RaymarchPassData data, RasterGraphContext context) =>
				{
					UpdateVolumetricFogMaterialParameters(data.VolumetricFogMaterial,
						data.LightData.mainLightIndex, data.LightData.additionalLightsCount, data.LightData.visibleLights);

					data.VolumetricFogMaterial.SetTexture(ShaderIDs._DownsampledCameraDepthTexture, data.DownsampledDepthTexture);

					Blitter.BlitTexture(context.cmd, Vector2.one, data.VolumetricFogMaterial, data.PassIndex);
				});

				return outputTexture;
			}
		}

		/// <summary>
		/// Renders the blur pass (chooses between compute and fragment shader).
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="volumetricFogTexture"></param>
		/// <param name="downsampledDepth"></param>
		/// <returns></returns>
		private TextureHandle RenderBlurPass(RenderGraph renderGraph, TextureHandle volumetricFogTexture,
			TextureHandle downsampledDepth)
		{
			if (_blurInCS)
				return RenderBlurComputePass(renderGraph, volumetricFogTexture, downsampledDepth);
			return RenderBlurFragmentPass(renderGraph, volumetricFogTexture);
		}

		/// <summary>
		/// Renders the blur pass using compute shader.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="volumetricFogTexture"></param>
		/// <param name="downsampledDepth"></param>
		/// <returns></returns>
		private TextureHandle RenderBlurComputePass(RenderGraph renderGraph, TextureHandle volumetricFogTexture,
			TextureHandle downsampledDepth)
		{
			using (var builder = renderGraph.AddComputePass<BlurPassData>("Volumetric Fog Blur (Compute)", out var passData))
			{
				// Create temp blur texture
				var desc = new TextureDesc(_rtWidth / 2, _rtHeight / 2)
				{
					colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
					enableRandomWrite = true,
					name = VolumetricFogBlurRTName
				};
				var tempBlurTexture = renderGraph.CreateTexture(desc);

				var fogVolume = VolumeManager.instance.stack.GetComponent<VolumetricFog>();
				passData.UseComputeShader = true;
				passData.BlurCS = _volumetricFogBlurCS;
				passData.BlurKernel = _volumetricFogBlurKernel;
				passData.BlurIterations = fogVolume.blurIterations.value;
				passData.Width = _rtWidth / 2;
				passData.Height = _rtHeight / 2;
				builder.UseTexture(volumetricFogTexture, AccessFlags.ReadWrite);
				passData.InputTexture = volumetricFogTexture;
				builder.UseTexture(tempBlurTexture, AccessFlags.Write);
				passData.TempBlurTexture = tempBlurTexture;
				builder.UseTexture(downsampledDepth);
				passData.DownsampledDepthTexture = downsampledDepth;

				builder.AllowPassCulling(false);
				builder.AllowGlobalStateModification(true);

				builder.SetRenderFunc(static (BlurPassData data, ComputeGraphContext context) =>
				{
					// Ping-pong blur between two textures
					int halfWidth = data.Width;
					int halfHeight = data.Height;
					Vector2 texelSize = new Vector2(1.0f / halfWidth, 1.0f / halfHeight);

					context.cmd.SetComputeVectorParam(data.BlurCS, ShaderIDs._BlurInputTexelSizeId, texelSize);

					int groupsX = IllusionRenderingUtils.DivRoundUp(halfWidth, 8);
					int groupsY = IllusionRenderingUtils.DivRoundUp(halfHeight, 8);

					for (int i = 0; i < data.BlurIterations; ++i)
					{
						context.cmd.SetComputeTextureParam(data.BlurCS, data.BlurKernel,
							ShaderIDs._BlurInputTextureId, data.InputTexture);
						context.cmd.SetComputeTextureParam(data.BlurCS, data.BlurKernel,
							ShaderIDs._BlurOutputTextureId, data.TempBlurTexture);
						context.cmd.SetComputeTextureParam(data.BlurCS, data.BlurKernel,
							ShaderIDs._DownsampledCameraDepthTexture, data.DownsampledDepthTexture);
						context.cmd.DispatchCompute(data.BlurCS, data.BlurKernel, groupsX, groupsY, 1);

						// Copy back for next iteration
						if (i < data.BlurIterations - 1)
						{
							context.cmd.GetNativeCommandBuffer().CopyTexture(data.TempBlurTexture, data.InputTexture);
						}
					}
				});

				// Return the blurred result (last iteration was written to TempBlurTexture)
				return passData.TempBlurTexture;
			}
		}

		/// <summary>
		/// Renders the blur pass using fragment shader.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="volumetricFogTexture"></param>
		/// <returns></returns>
		private TextureHandle RenderBlurFragmentPass(RenderGraph renderGraph, TextureHandle volumetricFogTexture)
		{
			using (var builder = renderGraph.AddUnsafePass<BlurPassData>("Volumetric Fog Blur (Raster)", out var passData))
			{
				// Create temp blur texture
				var desc = new TextureDesc(_rtWidth / 2, _rtHeight / 2)
				{
					colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
					name = VolumetricFogBlurRTName
				};
				var tempBlurTexture = renderGraph.CreateTexture(desc);

				var fogVolume = VolumeManager.instance.stack.GetComponent<VolumetricFog>();
				passData.UseComputeShader = false;
				passData.VolumetricFogMaterial = _volumetricFogMaterial.Value;
				passData.HorizontalBlurPassIndex = _volumetricFogHorizontalBlurPassIndex;
				passData.VerticalBlurPassIndex = _volumetricFogVerticalBlurPassIndex;
				passData.BlurIterations = fogVolume.blurIterations.value;
				builder.UseTexture(volumetricFogTexture, AccessFlags.ReadWrite);
				passData.InputTexture = volumetricFogTexture;
				builder.UseTexture(tempBlurTexture, AccessFlags.Write);
				passData.TempBlurTexture = tempBlurTexture;
				
				builder.AllowPassCulling(false);
				builder.AllowGlobalStateModification(true);

				builder.SetRenderFunc(static (BlurPassData data, UnsafeGraphContext context) =>
				{
					CommandBuffer unsafeCmd = CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);

					int blurIterations = data.BlurIterations;

					for (int i = 0; i < blurIterations; ++i)
					{
						Blitter.BlitCameraTexture(unsafeCmd, data.InputTexture, data.TempBlurTexture, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, data.VolumetricFogMaterial, data.HorizontalBlurPassIndex);
						Blitter.BlitCameraTexture(unsafeCmd, data.TempBlurTexture, data.InputTexture, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, data.VolumetricFogMaterial, data.VerticalBlurPassIndex);
					}
				});

				return passData.InputTexture;
			}
		}

		/// <summary>
		/// Renders the upsample pass (chooses between compute and fragment shader).
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="volumetricFogTexture"></param>
		/// <param name="downsampledDepth"></param>
		/// <param name="cameraColorTexture"></param>
		/// <param name="cameraDepthTexture"></param>
		/// <returns></returns>
		private TextureHandle RenderUpsamplePass(RenderGraph renderGraph, TextureHandle volumetricFogTexture,
			TextureHandle downsampledDepth, TextureHandle cameraColorTexture, TextureHandle cameraDepthTexture)
		{
			if (_upsampleInCS)
				return RenderUpsampleComputePass(renderGraph, volumetricFogTexture, downsampledDepth,
					cameraColorTexture, cameraDepthTexture);
			return RenderUpsampleFragmentPass(renderGraph, volumetricFogTexture, downsampledDepth,
				cameraColorTexture, cameraDepthTexture);
		}

		/// <summary>
		/// Renders the upsample pass using compute shader.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="volumetricFogTexture"></param>
		/// <param name="downsampledDepth"></param>
		/// <param name="cameraColorTexture"></param>
		/// <param name="cameraDepthTexture"></param>
		/// <returns></returns>
		private TextureHandle RenderUpsampleComputePass(RenderGraph renderGraph, TextureHandle volumetricFogTexture,
			TextureHandle downsampledDepth, TextureHandle cameraColorTexture, TextureHandle cameraDepthTexture)
		{
			using (var builder = renderGraph.AddComputePass<UpsamplePassData>("Volumetric Fog Upsample (Compute)", out var passData))
			{
				// Create output texture
				var desc = new TextureDesc(_rtWidth, _rtHeight)
				{
					colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
					enableRandomWrite = true,
					name = VolumetricFogUpsampleCompositionRTName
				};
				var outputTexture = renderGraph.CreateTexture(desc);

				passData.UseComputeShader = true;
				passData.UpsampleCS = _bilateralUpsampleCS;
				passData.UpsampleKernel = _bilateralUpSampleColorKernel;
				passData.UpsampleVariables = _shaderVariablesBilateralUpsampleCB;
				passData.Width = _rtWidth;
				passData.Height = _rtHeight;
				passData.ViewCount = IllusionRendererData.MaxViewCount;
				builder.UseTexture(volumetricFogTexture);
				passData.VolumetricFogTexture = volumetricFogTexture;
				builder.UseTexture(cameraColorTexture);
				passData.CameraColorTexture = cameraColorTexture;
				builder.UseTexture(downsampledDepth);
				passData.DownsampledDepthTexture = downsampledDepth;
				builder.UseTexture(cameraDepthTexture);
				passData.CameraDepthTexture = cameraDepthTexture;
				builder.UseTexture(outputTexture, AccessFlags.Write);
				passData.OutputTexture = outputTexture;

				builder.AllowPassCulling(false);
				builder.AllowGlobalStateModification(true);

				builder.SetRenderFunc(static (UpsamplePassData data, ComputeGraphContext context) =>
				{
					ConstantBuffer.Push(context.cmd, data.UpsampleVariables, data.UpsampleCS, ShaderIDs.ShaderVariablesBilateralUpsample);

					// Inject all the input buffers
					context.cmd.SetComputeTextureParam(data.UpsampleCS, data.UpsampleKernel, ShaderIDs._LowResolutionTexture, data.VolumetricFogTexture);
					context.cmd.SetComputeTextureParam(data.UpsampleCS, data.UpsampleKernel, ShaderIDs._CameraColorTexture, data.CameraColorTexture);
					context.cmd.SetComputeTextureParam(data.UpsampleCS, data.UpsampleKernel, ShaderIDs._DownsampledCameraDepthTexture, data.DownsampledDepthTexture);

					// Inject the output textures
					context.cmd.SetComputeTextureParam(data.UpsampleCS, data.UpsampleKernel, ShaderIDs._OutputUpscaledTexture, data.OutputTexture);

					// Upscale the buffer to full resolution
					int groupsX = IllusionRenderingUtils.DivRoundUp(data.Width, 8);
					int groupsY = IllusionRenderingUtils.DivRoundUp(data.Height, 8);
					context.cmd.DispatchCompute(data.UpsampleCS, data.UpsampleKernel, groupsX, groupsY, data.ViewCount);
				});

				return outputTexture;
			}
		}

		/// <summary>
		/// Renders the upsample pass using fragment shader.
		/// </summary>
		/// <param name="renderGraph"></param>
		/// <param name="volumetricFogTexture"></param>
		/// <param name="downsampledDepth"></param>
		/// <param name="cameraColorTexture"></param>
		/// <param name="cameraDepthTexture"></param>
		/// <returns></returns>
		private TextureHandle RenderUpsampleFragmentPass(RenderGraph renderGraph, TextureHandle volumetricFogTexture,
			TextureHandle downsampledDepth, TextureHandle cameraColorTexture, TextureHandle cameraDepthTexture)
		{
			using (var builder = renderGraph.AddRasterRenderPass<UpsamplePassData>("Volumetric Fog Upsample (Raster)", out var passData))
			{
				// Create output texture
				var desc = new TextureDesc(_rtWidth, _rtHeight)
				{
					colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
					name = VolumetricFogUpsampleCompositionRTName
				};
				var outputTexture = renderGraph.CreateTexture(desc);

				passData.UseComputeShader = false;
				passData.VolumetricFogMaterial = _volumetricFogMaterial.Value;
				passData.PassIndex = _volumetricFogDepthAwareUpsampleCompositionPassIndex;
				builder.UseTexture(volumetricFogTexture);
				passData.VolumetricFogTexture = volumetricFogTexture;
				builder.UseTexture(cameraColorTexture);
				passData.CameraColorTexture = cameraColorTexture;
				builder.UseTexture(downsampledDepth);
				passData.DownsampledDepthTexture = downsampledDepth;
				builder.UseTexture(cameraDepthTexture);
				passData.CameraDepthTexture = cameraDepthTexture;
				builder.SetRenderAttachment(outputTexture, 0);
				passData.OutputTexture = outputTexture;
				
				builder.AllowPassCulling(false);
				builder.AllowGlobalStateModification(true);

				builder.SetRenderFunc(static (UpsamplePassData data, RasterGraphContext context) =>
				{
					data.VolumetricFogMaterial.SetTexture(ShaderIDs._VolumetricFogTexture, data.VolumetricFogTexture);
					data.VolumetricFogMaterial.SetTexture(ShaderIDs._DownsampledCameraDepthTexture, data.DownsampledDepthTexture);

					Blitter.BlitTexture(context.cmd, data.CameraColorTexture, Vector2.one, data.VolumetricFogMaterial, data.PassIndex);
				});

				return outputTexture;
			}
		}

		/// <summary>
		/// Disposes the resources used by this pass.
		/// </summary>
		public void Dispose()
		{
			_downsampleDepthMaterial.DestroyCache();
			_volumetricFogMaterial.DestroyCache();
			_downsampledCameraDepthRTHandle?.Release();
			_volumetricFogRenderRTHandle?.Release();
			_volumetricFogBlurRTHandle?.Release();
			_volumetricFogUpsampleCompositionRTHandle?.Release();
		}

		private static class ShaderIDs
		{
			public static readonly int _CameraColorTexture = MemberNameHelpers.ShaderPropertyID();

			public static readonly int _LowResolutionTexture = MemberNameHelpers.ShaderPropertyID();

			public static readonly int _OutputUpscaledTexture = MemberNameHelpers.ShaderPropertyID();

			public static readonly int ShaderVariablesBilateralUpsample = MemberNameHelpers.ShaderPropertyID();

			public static readonly int _DownsampledCameraDepthTexture = MemberNameHelpers.ShaderPropertyID();

			public static readonly int _VolumetricFogTexture = MemberNameHelpers.ShaderPropertyID();

			public static readonly int _VolumetricFogOutput = MemberNameHelpers.ShaderPropertyID();

			public static readonly int FrameCountId = Shader.PropertyToID("_FrameCount");

			public static readonly int CustomAdditionalLightsCountId = Shader.PropertyToID("_CustomAdditionalLightsCount");

			public static readonly int DistanceId = Shader.PropertyToID("_Distance");

			public static readonly int BaseHeightId = Shader.PropertyToID("_BaseHeight");

			public static readonly int MaximumHeightId = Shader.PropertyToID("_MaximumHeight");

			public static readonly int GroundHeightId = Shader.PropertyToID("_GroundHeight");

			public static readonly int DensityId = Shader.PropertyToID("_Density");

			public static readonly int AbsortionId = Shader.PropertyToID("_Absortion");
			
			public static readonly int ProbeVolumeContributionWeigthId = Shader.PropertyToID("_ProbeVolumeContributionWeight");

			public static readonly int TintId = Shader.PropertyToID("_Tint");

			public static readonly int MaxStepsId = Shader.PropertyToID("_MaxSteps");

			public static readonly int TransmittanceThresholdId = Shader.PropertyToID("_TransmittanceThreshold");

			public static readonly int AnisotropiesArrayId = Shader.PropertyToID("_Anisotropies");

			public static readonly int ScatteringsArrayId = Shader.PropertyToID("_Scatterings");

			public static readonly int RadiiSqArrayId = Shader.PropertyToID("_RadiiSq");

			// Blur compute shader properties
			public static readonly int _BlurInputTextureId = Shader.PropertyToID("_BlurInputTexture");
			
			public static readonly int _BlurOutputTextureId = Shader.PropertyToID("_BlurOutputTexture");
			
			public static readonly int _BlurInputTexelSizeId = Shader.PropertyToID("_BlurInputTexelSize");
		}
	}
}
