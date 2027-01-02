# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [1.6.1] - 2027-01-02

### Added

- Support object motion vectors for transparent surfaces so moving transparent clothes and hair stay sharp and stable with temporal upscaling and DLSS Neural Rendering.

## [1.6.0] - 2027-01-02

### Changed

- Rebuild volumetric fog around a 3D voxel grid instead of applying it as a screen-space post-processing effect.
- Render fog at the depth of individual surfaces so hair, glass, and water blend naturally with light shafts.
- Fog now attenuates light more naturally, so existing scenes may need adjustments to fog density or scattering strength.

### Fixed

- Reduce flickering in volumetric light shafts and color trails during camera movement.
- Reduce noise in high-resolution screenshots with volumetric fog or ray-traced global illumination.

## [1.5.1] - 2026-12-31

### Added

- Select the active upscaler at runtime with `r.upscaler`, falling back to the first supported and allowed entry in the pipeline asset's priority list when empty or unavailable.

### Changed

- Replace `DLSSSuperResolution` with `UpscalerSelection` (`UpscalerSelection.Resolve` and `UpscalerSelection.IsAvailable`) for querying and resolving runtime upscalers.

### Fixed

- Stop convolution bloom from flickering with DLSS Super Resolution by filtering the upscaled output before color grading.

## [1.5.0] - 2026-12-26

### Added

- Turn DLSS Super Resolution off or override its quality at runtime with `r.dlss` and `r.dlss.quality`, without changing the pipeline asset. `DLSSSuperResolution.IsAvailable` tells settings UI whether the pipeline asset selects it on the current device.

### Changed

- IllusionRP and UnityRHI now require Unity 6.7 and URP 17.7. The sample project uses Addressables 4.2 and requires new binary catalogs for content built with Addressables 2.9.
- Select NVIDIA DLSS in the URP upscaler priority list and choose Quality Mode or Custom Scaling in its resolution settings.
- Update shadows, transparent depth, bloom, and shader variant selection for URP 17.7. IllusionRP reflections remain independent of URP reflections.
- Skip contact shadow filtering in fully unoccluded regions.
- Build the RTGI acceleration structure before rendering shadows and skip unnecessary directional shadow rays in Performance mode.
- Reuse unchanged RTGI light sampling data and avoid rebaking cubemap and gradient skies when only the sun moves.
- Speed up light sampling for RTGI and path tracing in scenes dominated by a few bright lights.

### Fixed

- Restore Hybrid Lit, SpeedTree 7, and volumetric fog shader compatibility with Unity 6.7.
- Restore per-pass CPU and GPU timings in the Rendering Debugger on Unity 6.7.
- Correct RTGI light sampling and radiance cache updates when local light feedback is unavailable.
- Defer ray tracing plugin updates requested during Play Mode until the Editor returns to Edit Mode.
- Keep the depth source variants of URP ambient occlusion that Volumes can select at runtime.
- Prevent color banding on near-black backgrounds with DLSS Super Resolution.
- Keep the camera alpha unchanged when blending convolution bloom.
- Rebuild shaders cached by Unity content builds when the IllusionRP variant stripping policy changes.

## [1.4.6] - 2026-12-20

### Added

- Support runtime inline ray tracing material evaluators with standard coverage descriptors and a pre-initialized BRDF overload for custom Lit lighting.

### Changed

- Update the native D3D12 graphics host for shared raster override observation and immutable pipeline library lifetimes.
- Use Unity EntityId for object tracking and camera histories without narrowing identifiers to 32 bits.
- Isolate IllusionRP reflections from URP's SSR keyword. Rebuild assemblies that use `IllusionShaderKeywords._SCREEN_SPACE_REFLECTION` to pick up its new value. Update custom shaders to `_ILLUSION_SCREEN_SPACE_REFLECTION` or re-export them from the updated templates.

### Fixed

- Clear the inline ray tracing resource table after GPU completion on scene unload, application exit, Play Mode transitions and script reload, and skip RTGI on Editor transition cameras while suspended.
- Defer opacity micromap bake-input and index buffer disposal until the native backend releases them past the governing GPU frame fence, and flush detaches when leaving Play Mode.
- Fix renderer feature pass cleanup in the Editor without releasing URP's global constant buffers, and bind DLSS Neural Rendering textures safely in single-threaded rendering mode.
- Fix half-resolution SSGI drifting to one side when the render width or height is odd.
- Prevent reflection probes from inheriting screen-space ambient occlusion from another camera.
- Allow the Editor to update the ray tracing plugin while it is in use and prompt once to restart.
- Stop reporting missing ray tracing passes for materials without a matching submesh.
- Fix depth pyramid generation and transparent compositing with MSAA, and preserve opaque reflection and ambient occlusion masks when transparent depth is enabled.

## [1.4.5] - 2026-12-05

### Added

- Add opt-in custom Lit lighting and native extra color-pass authoring.
- Share material pass synchronization with runtime editors.
- Add offscreen capture with Ceres, so high-resolution screenshots no longer need to wait for temporal effects to warm up and can retain DLSS Neural Rendering.

### Changed

- Reduce main-thread stalls when DLSS Neural Rendering starts on a camera or changes resolution.

### Fixed

- Release ray traced global illumination resources promptly after offscreen captures to limit memory buildup during repeated screenshots.
- Apply receiver-side shadow bias consistently across light types.
- Support reused passes with source-relative includes, helper resource parameters and anisotropic samplers in inline evaluators.
- Fix optical input types, refraction color requirements and destroyed shadow materials.
- Restore GGX environment highlights for Fabric Fiber when sheen is disabled.
- Fix contact shadows and their denoiser sampling transparent post-depth instead of opaque pre-depth, preventing bright speckles behind OIT hair fringes.

## [1.4.4] - 2026-11-01

### Added

- Add a `Fiber` choice to Fabric anisotropy: a highlight cone around a fiber direction, bent toward the normal by a shift, for satin-like cloth. Graphs drive it through the new `Fiber Direction` and `Fiber Shift` ports. Path tracing renders it as Silk anisotropy across the fiber.
- Add a `Rim Power` input to the Hair template for the exponent of its grazing-angle rim light. It defaults to the previous fixed exponent, so existing hair keeps its look.
- Add `Auto Generate Evaluators` to `Project Settings > Graphics > IllusionRP`. Turn it off to stop inline evaluators regenerating while you edit shaders, then run `Tools > IllusionRP > Generate Inline Evaluators` when you are ready.

### Changed

- Replace the Fabric `Anisotropy Surface` toggle with an `Anisotropy` option (`Off`, `GGX`, `Fiber`). Materials that enabled the toggle must select `GGX`.
- Light hair cards with direct diffuse light on both faces, so the side of a card turned away from the light is no longer black.
- Write IllusionRP, UnityRHI and native plugin logs under one prefix per product and keep routine lifecycle and timing messages out of the Console. Turn on `Verbose Logging` in `Project Settings > Graphics > IllusionRP`, or set the `r.verboselog` runtime variable, to see them.

### Fixed

- Fix convolution bloom streaks flickering on a still image with temporal anti-aliasing. Bloom now reads the resolved TAA output and is added in the uber post-processing pass after TAA, which `IllusionRPPostProcessData` replaces with its own shader.
- Fix flickering bright speckles in ray traced global illumination with the RELAX denoiser by enabling its firefly suppression.
- Fix inline evaluator generation running on every material save. Only a material that selects a path tracing variant without an evaluator regenerates.
- Fix inline ray tracing rebuilding its pipelines after every script reload and Play Mode change.

## [1.4.3] - 2026-10-24

### Added

- Add inline ray tracing to path tracing and ray traced global illumination. Materials are evaluated from their `PathTracing` passes with bindless ray queries, so tracing cost no longer grows with the number of instances in the scene.
- Support Shader Execution Reordering (SER) on supported NVIDIA hardware.
- Add opacity micromaps for alpha-tested static geometry in Play Mode and players, speeding up rays through foliage.

### Changed

- Replace `top.kuanmi.unityrhi` and `top.kuanmi.unityrhi.native` with `com.kurisu.unityrhi`, which ships its native plugins and the D3D12 Agility SDK runtime they need.
- Sample alpha-test coverage at the texture's finest level in path tracing and ray traced global illumination, so what a ray can hit no longer depends on its distance or angle.
- Turn path tracing off by default on new `Illusion Graphics` renderer features. The ray tracing native plugin is installed and inline programs are generated only once a renderer enables path tracing or ray traced global illumination.

### Fixed

- Fix skinned meshes freezing in their last pose during path tracing.
- Fix path tracing failing in players when emissive meshes have Read/Write disabled.
- Fix the ray traced global illumination denoiser waiting for the render thread every frame.

## [1.4.2] - 2026-10-17

### Added

- Add HD Glass and HD Thin Glass shaders for transmissive surfaces that path tracing refracts through or passes straight through.
- Add the `r.debug.pathtracing.reference` runtime variable, which renders Game cameras with Reference path tracing in players as well, and make path tracing Ray Reconstruction availability public on the renderer feature.

### Changed

- Treat base color alpha as opacity for refractive path tracing transmission in Lit graphs, matching their raster refraction.
- Stop the UnityRHI native plugin from logging DLSS, ray reconstruction and DLSS Neural Rendering instance creation and release by default.
- Skip any-hit shaders on opaque geometry in path tracing and ray traced global illumination. Shaders that alpha clip through defines instead of material keywords need an AlphaTest or later render queue to keep their alpha clip.
- Skip light sampling feedback and motion data that no path tracing or ray traced global illumination pass reads.
- End radiance cache updates early on cached entries in ray traced global illumination's Quality mode.
- Share one compact material storage among path tracing material families. Together with the changes above, path tracing is 10–14% faster in the Bistro scenes.
- Render the HD Lit, HD Fabric, HD Skin and HD Hair shaders in the AlphaTest queue, so path tracing and ray traced global illumination keep their alpha clip and shadow transmission.

### Fixed

- Run the native ray tracing plugins on the D3D12 Agility SDK that Unity ships, so ray traced global illumination and path tracing no longer crash the Editor when the native package is referenced from outside the project.

## [1.4.1] - 2026-10-14

### Added

- Add luminance-preserving Reinhard tonemapping to Advanced Tonemapping.
- Add hash grid, cache occupancy and hash collision debug views for the radiance cache of ray traced global illumination's Quality mode.

### Changed

- Keep the ray tracing scene current from engine change notifications instead of rescanning every renderer each frame, so ray traced global illumination and path tracing no longer slow down as scenes grow.
- Stop the NRD native plugin from logging denoiser instance creation, recreation and release by default.

### Fixed

- Apply Advanced Tonemapping settings to path traced cameras as well as raster cameras.
- Fix the "Releasing render texture that is set to be RenderTexture.active" warning when the renderer feature is recreated in the Editor.

## [1.4.0] - 2026-10-12

### Added

- Add PRTGI sector relighting, camera cascades and a ray traced baker with configurable sample count and surfel merge distance.
- Add ray traced global illumination for raster cameras, based on ReSTIR GI.

### Changed

- Strip unused SH and reflection probe atlas variants.
- Merge the ray traced global illumination resampling and final shading ray tracing shaders into one shader.

### Fixed

- Fix Android Vulkan variants failing to compile with PRTGI enabled, and path tracing passes failing to compile in the Editor on mobile build targets.

## [1.3.2] - 2026-10-2

### Added

- Add Path Tracing based on RTXPT, with Reference (progressive accumulation) and Realtime (DLSS Ray Reconstruction) modes, path traced Lit, Fabric, Skin, Hair and Water materials, and a Path Tracing Rendering Debugger panel.
- Add Display Emissive Mesh to rectangle area lights.
- Add wet surface decals for Lit, Skin, Fabric and Hair, consistent with SSR, SSGI and ambient occlusion.
- Add `DiffusionProfileMaterialUtility` for assigning diffusion profiles to materials from editor scripts.

### Changed

- Move the Illusion Rendering Debugger into Unity's Rendering Debugger as the Illusion Features and Illusion Debug panels.

### Fixed

- Fix the velvet Fabric sheen distribution and the Fabric anisotropic roughness and specular normalization.
- Fix Water SSR data reading the pre-water depth without declaring it as a render graph input.
- Fix reflection probe captures applying the camera exposure.

## [1.3.1] - 2026-9-19

### Added

- Add screen-space Sun Shafts post-processing with Volume, renderer feature, runtime config, debugger, caster tracking, quality, and blend controls.

### Changed

- Update the rectangle area light sample with an explicit SSR profile and revised presentation settings.

### Fixed

- Fix rectangle area-light shadow caster lists ignoring rendering layer masks.
- Fix Water area-light shadow variants and stabilize legacy screen-space reflections when sampled scene depth is invalid or represents the sky.

## [1.3.0] - 2026-8-29

### Added

- Port HDRP rectangle area lights: LTC lighting for Lit, Skin, Fabric, Eye and Hair, EVSM / PCSS area shadows, 2D cookies.
- Integrate experimental DLSS Neural Rendering.
- Register screenshot capture hooks with Ceres when installed.
- Expose `IllusionRendererFeature.IsDLSSNeuralRenderingAvailable` for runtime settings UI.

### Fixed

- Fix fragment shadow bias for every active main-light cascade, independent of visible-light count.
- Fix GTAO half-resolution denoising, upsampling, and render resource handling.
- Fix contact-shadow depth binding and HD Skin lighting and shader generation.
- Fix per-object PCF quality when URP main-light shadows are disabled.
- Fix transparent receivers missing additional-directional per-object shadows.

## [1.2.6] - 2026-8-22

### Added

- Add renderer-level World Scale conversion across IllusionRP world-space effects.
- Add camera-level selection of the directional light used by per-object shadows, including Forward+ additional directional lights.
- Add adaptive per-object shadow tile allocation with screen-coverage budgeting and MaxRects atlas packing.

## [1.2.5] - 2026-8-10

### Fixed

- Restore the established keyword stripping rules while retaining target-renderer-aware pass stripping.
- Ignore inactive Illusion renderer features when gathering shader capabilities.
- Fix Convolution Bloom producing invalid output after Editor startup or GPU resource recreation by rebuilding stale OTF data and preserving its RenderGraph dependencies.
- Fix optimized high-quality convolution relying on compute shader keyword state leaked by a preceding OTF update.

## [1.2.4] - 2026-6-13

### Added

- Add target-renderer-aware keyword prefiltering and IllusionRP-specific pass stripping.
- Add temporal capture readiness reporting for screenshot warmup across TAA, SSGI, SSR, and screen-space shadows.
- Add transparent screen-space reflections for water surfaces, including water surface data rendering and debug visualization.
- Add a pre-refraction scene color copy for forward screen-space refraction.
- Add GGX environment energy compensation for Lit and Skin reflections.

### Changed

- Run IllusionRP pass rules after the URP shader preprocessor so both stripping stages can remove independently unreachable inputs.
- Improve PCSS penumbra mask generation, sampling, and screen-space shadow integration.

### Fixed

- Fix unused-variant setting evaluation and restore safe keyword prefiltering when custom stripping is disabled.
- Fix OIT pass stripping by distinguishing the `OITTransparent` Pass Name from the `OIT` LightMode.
- Fix screen-space shadow temporal accumulation artifacts by improving history validation and aligning reprojection behavior with HDRP.
- Fix skin transmission lighting to preserve the raw light-facing term for backlit evaluation.
- Fix skin Fresnel F0 storage to preserve RGB values when metallic or color-tinted F0 expressions are used.
- Fix SSGI half-resolution ray tracing and reprojection coordinate mapping by using the same representative low-resolution pixel mapping as HDRP.
- Fix color pyramid render target sizing under render scale and dynamic resolution by using the camera target descriptor size.
- Fix Motion Vectors Debug output under URP RenderGraph by rendering through a temporary debug texture before the final camera-color blit.
- Fix `_TaaFrameInfo` channel ordering so SSR blue-noise sampling uses the frame count while PCSS and per-object shadow jitter use the TAA frame index.
- Fix hair transparent overdraw depth coverage by aligning the post-depth cutoff with the OIT cutoff.
- Fix PRT GBuffer capture on Unity 6, including LOD0 selection and albedo preservation.
- Fix invalid SSR GGX samples continuing into ray tracing.
- Fix Skin pre-integrated FGD input to avoid applying view Fresnel twice.
- Fix Skin metallic F0 handling while preserving diffusion-profile Fresnel for subsurface lighting.
- Fix Skin SSS diffuse albedo attenuation when using the Specular workflow.
- Fix PRT reflection normalization max factor upload.
- Fix water environment reflection fallback normalization.
- Fix contact shadow ray bias for URP absolute world-space positions.

## [1.2.3] - 2026-6-6

### Added

- Add temporal accumulation and denoising for screen-space shadows.

### Changed

- Streamline ForwardGBuffer depth-normal handling.
- Align exposure and temporal history with per-camera state.
- Improve SSGI half-resolution history and validation handling.
- Improve PRT probe volume rolling relight updates.

### Fixed

- Fix hair Marschner specular scaling and gating.
- Fix SSGI validation errors at half resolution.
- Fix screen-space shadow history resolution multiplier.
- Fix transparent post-depth handling under URP depth priming.
- Fix per-object shadow caster pass handling.
- Fix PRT relight rolling update issues.
- Fix SSGI denoising radius for absolute world-space signals.
- Fix SSGI half-resolution edge history rejection flicker.

## [1.2.2] - 2026-2-2

### Fixed

- Fix ScreenSpaceShadowsPass exception when penumbra mask is too small.
- Fix MipGenerator memory leak.
- Fix ExposureDebugPass not work.
- Optimize ConvolutionBloomPass.
- Fix ScreenSpaceReflection FragSSRLinearSS compile error.
- Fix FFTRadixN compilation unroll error.

## [1.2.1] - 2026-1-24

### Fixed

- Fix prt probe incorrect debug effects after enabling MultiRelight.
- Fix HD Skin missing DepthNormals Pass.
- Fix StencilVRSGenerationPass build exception.
- Fix Vulkan shader compilation error in UnpackNormal method.
- Fix AdaptiveProbeVolume support for SSGI.
- Fix material compilation error when enable AdaptiveProbeVolume.

## [1.2.0] - 2026-1-21

This version is compatible with Unity 6. Old version for Unity 2022 and Unity 2023 has been moved to [urp14 branch](https://github.com/AkiKurisu/IllusionRP/tree/urp14).

### Changed

- Update all passes to Unity 6.3 and URP 17.
- Remove UNITY_2023_1_OR_NEWER macro.
- Remove Graphics Fence pass.
- Remove ComputeConstantBuffer utility.
- Remove SetGlobalVariablesPass.
- Remove Native Render Pass debug option.
- Remove requireEarlyMotionVector option.
- Disable Async Compute by default (Known issues).
- Remove the second blit in VolumetricFogPass.
- Remove the second blit in ExposurePass.
- Make all ASE shaders to compatiable to URP 17.

### Added

- Add VRS (Variable Rate Shading) support with StencilVRSGenerationPass and StencilVRSDebugPass.
- Add IllusionTransformWorldToShadowCoord override.

### Fixed

- Fix CameraPreDepth format.
- Fix SubsurfaceScatteringPass.cs.
- Fix GTAO half resolution bug.
- Fix SSGI half resolution bug.
- Fix preview camera null exception bug.
- Fix depth copy bug.
- Fix RenderTexture null exception in PRTProbeVolume.
- Fix Subsurface Scattering Clear Color bug.
- Fix Transparency depth bug.
- Fix SetGlobalVariablesPass GfxDeviceD3D12::SetComputeBufferData error.
- Fix subsurface scattering not work.

## [1.1.6] - 2026-1-11

This version is compatible with Unity 2022.3.62f1 and 2023.2.22f1.

### Compatibility

Following features are now compatible with RenderGraph.

- `ScreenSpaceGlobalIlluminationPass`
- `VolumetricFogPass`

All features are now compatible with Unity 2023's RenderGraph, but there are still many issues with the RenderGraph in the 2023 URP version, so its use is not recommended at this time.

### Fixed

- Fix ForwardGBuffer Pass crash when using RenderGraph in Unity 2023.
- Fix PRTProbeVolume null exception bug.
- Fix ConvolutionBloom null exception bug when using RenderGraph in Unity 2023.
- Fix ScreenSpaceShadowsPass not use predepth texture when using RenderGraph in Unity 2023.
- Fix SubsurfaceScatteringPass exception when volume is disabled when using RenderGraph in Unity 2023.

## [1.1.5] - 2026-1-10

This version is compatible with Unity 2022.3.62f1 and 2023.2.22f1.

### Compatibility

Following features are now compatible with RenderGraph.

- `SubsurfaceScatteringPass`
- `DiffuseShadowDenoisePass`
- `ContactShadowsPass`
- `SyncGraphicsFencePass` (No need when using RenderGraph)

### Fixed

- Fix GTAO scene view bug when using RenderGraph in Unity 2023.
- Fix SSR scene view bug when using RenderGraph in Unity 2023.
- Fix ConvolutionBloomPass blend result incorrect bug when using RenderGraph in Unity 2023.
- Fix copy depth and transparency bug when using RenderGraph in Unity 2023.

## [1.1.4] - 2026-1-8

This version is compatible with Unity 2022.3.62f1 and 2023.2.22f1.

### Compatibility

Following features are now compatible with RenderGraph.

- `AdvancedTonemappingPass`
- `MotionVectorsDebugPass`
- `PRTRelightPass`
- `ScreenSpaceReflectionPass`
- `ConvolutionBloomPass`

### Fixed

- Fix GroundTruthAmbientOcclusionPass missing CameraNormalTexture.
- Fix Motion Vectors Debug Pass for Unity 2023.1 compatibility.
- Fix Apply Exposure not work for Unity 2023.1 compatibility.

## [1.1.3] - 2026-1-6

This version is compatible with Unity 2022.3.62f1 and 2023.2.22f1.

### Compatibility

Following features are now compatible with RenderGraph.

- `SetKeywordPass` 
- `ExposurePass`
- `ExposureDebugPass`
- `SetGlobalVariablesPass`
- `PostProcessingPostPass`
- `ColorPyramidPass`
- `ScreenSpaceShadowsPass`
- `ScreenSpaceShadowsPostPass`
- `GroundTruthAmbientOcclusionPass`
- `PerObjectShadowCasterPass`
- `PerObjectShadowCasterPreviewPass`

### Fixed

- Fix PreIntegratedFGD performance bug introduced from 1.1.2.

## [1.1.2] - 2026-1-3

This version is compatible with Unity 2022.3.62f1.

### Added

- Allow use metallic port in Skin Template.

### Compatibility

Following features are now compatible with RenderGraph.

- `DepthPyramidPass` 
- `WeightedBlendedOITPass` 
- `TransparentOverdrawPass` 
- `CopyHistoryColorPass` 
- `ForwardGBufferPass` 
- `TransparentCopyPreDepthPass` 
- `TransparentCopyPostDepthPass` 
- `TransparentDepthNormalPostPass` 
- `TransparentDepthOnlyPostPass` 
- `PreIntegratedFGDPass`

### Changed

- Remove unused lighting functions.
- Refactor renderer setup into dedicated SetupPass.
- Refactor DepthPyramidPass to use strongly-typed pass data and ComputePass APIs for Unity 2023.1 or newer. 
- Update shader and C# code to conditionally include RTHandleScale and related clamping functions based on Unity version. 
- Change LitOITPassFragment to return an OITFragmentOutput struct instead of using out parameters. 
- Refactor OIT pass for RenderGraph and data structure.
- Refactor depth and normal texture handling in transparency passes.
- Refactor PreIntegratedFGD to use RTHandle and RenderGraph.

### Fixed

- Fix prt bake validity execption.

## [1.1.1] - 2025-12-27

This version is compatible with Unity 2022.3.62f1.

### Added
- Add Enable Relight Shadow.
- Add PRT Per-Probe Invalidate.
- Add PRT Per-Probe Intensity.

### Changed
- Remove HDFabric ASE transparency and transmission effect.
- Disable SSGI when use Lightmap.

### Fixed
- Fix PRTProbeVolume relight may miss probe.
- Fix PRTGI toggle not work in debugger.

## [1.1.0] - 2025-12-21

This version is compatible with Unity 2022.3.62f1.

### Added
- Add MicroShadows.
- Add Diffuse_GGX_Rough model from Unreal 5.
- Add Multi Scattering options for Hair Template.
- Add diffuse model options for Skin Template.

### Changed
- Remove _USE_LIGHT_FACING_NORMAL macro.
- Remove HAIR_PERFORMANCE_HIGH macro.
- Skin shading model now calculate low frequency normal for diffuse GI.
- Remove PixelSetAsNoMotionVectors.

### Fixed
- Fix marschner hair float precision.
- Fix KajiyaKayDiffuseAttenuation use wrong input, replace N with Tangent.
- Fix missing ForwardGBuffer pass of hair.
- Fix NullReferenceException when IllusionRendererFeature is first added to the renderer asset.
- Fix incorrect use of half for lighting attenuation.
- Fix TemporalFilter historyUV.

## [1.0.0] - 2025-12-06

First release.

This version is compatible with Unity 2022.3.62f1.
