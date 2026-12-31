# Rendering Pipeline

| Field | Value |
|---|---|
| Version | 1.5.1 |
| Status | Living |
| Date | 2026-12-31 |
| Related Specs | [Render Resources](render-resources.md), [Materials and Shaders](materials-and-shaders.md) |

IllusionRP extends URP's Universal Renderer through a renderer feature rather than owning a separate raster pipeline. Forward and Forward+ are the supported material paths. URP retains its standard stages; IllusionRP inserts feature work and publishes the state its materials consume.

## Ownership

- URP owns camera culling, standard shadows, attachments, opaque/skybox/transparent drawing, motion and built-in post-processing.
- The Illusion renderer feature owns pass lifetime, serialized capabilities and per-camera scheduling. Each renderer has at most one instance.
- Renderer state owns shared current-frame resources and isolated per-camera histories; [Render Resources](render-resources.md) defines their lifetimes.
- Resource assets include required shaders and lookup data. Volumes blend camera parameters; runtime configuration gates enabled capabilities.
- Scene components supply registered inputs such as decals, light anchors, shadow casters and probes without transferring scene ownership.

Deferred cameras skip Forward GBuffer, wet surfaces and [area lights](area-lights.md). Existing Deferred pass topology does not imply support for IllusionRP's Forward material contract.

## Native D3D12 lifetime

The native graphics host owns the entry points shared by inline ray tracing and raster overrides. A raster client registers once per device before acquiring pipelines. It observes graphics pipelines both at creation and when loaded from a library. An override applies to one indexed draw or one indirect command and restores the previous pipeline before returning. Unmatched draws run unchanged.

Pausing a client waits for active substitutions to finish without removing the host's entry points. The client clears its command-list selections but continues tracking device mappings and retains reusable pipeline identities across Play Mode sessions. Each recording session explicitly resumes selection. Unregistration waits for callbacks to finish before the client releases its tables or unloads. Device shutdown detaches the observer even if the client has already stopped.

A native pipeline library owns an immutable copy of its serialized input for its entire lifetime. Closing the scene, ending the plug-in session or clearing the Editor cache must not invalidate that copy. Saving the updated library does not require the caller's original buffer.

## Enablement

Work requires serialized capability, runtime permission, active Volume where applicable, eligible camera and supported rendering path/device. Post effects additionally require pipeline and camera post-processing. Compute preference never overrides missing compute support.

Turning off a feature skips its work while preserving neutral publication, state reset and history invalidation. Runtime and Volume controls cannot enable a capability removed from the build. Feature-specific eligibility belongs to its specification; [Transparency](transparency.md), [PRT](precomputed-radiance-transfer.md), [Ray Traced Global Illumination](ray-traced-global-illumination.md), [Area Lights](area-lights.md) and [Wet Surfaces](wet-surface-decals.md) define their producer chains.

## Global state

Camera setup establishes global state before IllusionRP consumers run, so no camera inherits another camera's keywords or bindings. Stable SSR, AO, SSGI, subsurface, PRT, area-light and material capability states follow serialized settings. Runtime disablement uses neutral inputs without requiring another material variant.

Frame-varying shadow production differs: screen-space main-light shadows are enabled for opaque drawing and restored to shadow-map state after opaques. Transparent per-object shadow eligibility also respects preview-camera exclusions.

Global names form a shader interface but neither own resources nor establish graph dependencies. A producer that changes state must restore it or publish its replacement at a defined boundary. [Shader Variant Stripping](shader-variant-stripping.md) follows these actual reachable states.

## Frame order

| Boundary | IllusionRP work in dependency order |
|---|---|
| Camera setup | Camera state, exposure inputs, global capabilities, lookup publication and wet reset. |
| Before shadows | RTGI requests the [ray tracing scene](ray-tracing-scene.md) build on the graphics queue. |
| Before/at depth prepass | Tonemapping setup, then Forward GBuffer for supported paths. |
| After prepass | Preserve opaque depth; depth pyramid; wet surface updates; transparent post-depth; AO; opaque SSR; per-object shadows, area lights and contact shadows; contact denoise and PRT; SSGI, or ray traced global illumination in its place. |
| Before opaques | SSR publication, screen-space shadow production/filtering and split subsurface lighting. |
| After opaques, before skybox | Restore main-shadow state; pre-refraction copy; water data; transparent SSR. |
| After skybox, before transparents | [Volumetric fog](volumetric-fog.md) (MaxZ depth mask, voxelization, temporal lighting/integration, optional spatial filter and opaque/skybox composite, publishing the 3D volume globally). |
| URP transparents | Conventional transparent color (consumes 3D volumetric fog at fragment radial distance when active). |
| After transparents | OIT; post-depth restore; stencil VRS and transparent overdraw; color pyramid and required depth/normal history. |
| Before post-processing | Sun shafts; automatic exposure; history-color copy; convolution bloom. |
| After post-processing | VRS debug and history bookkeeping; optional DLSS Neural Rendering; final debug views. |

Convolution bloom must not see temporal jitter. With IllusionRP's uber post shader and active DLSS Super Resolution, bloom defers until DLSS writes the current frame's resolved full-resolution color, filters that output in the same frame, and composites in the uber pass before grading. Otherwise, with a valid resolved TAA history and IllusionRP's uber post shader, bloom filters the previous frame's resolved TAA output and composites in the uber pass after TAA. History bookkeeping clears that input after post-processing. When neither applies, bloom filters the current camera color and blends before post-processing.

New dependencies use explicit recorded resource chains or distinct injection points, not incidental enqueue order. URP's own stages remain at their standard points. Per-object source selection and temporary light-layer changes happen before culling and are restored when the camera ends.

## Cameras

| Camera | Contract |
|---|---|
| Base Game | Eligible for all supported features. |
| Overlay Game | Uses base-camera feature rules except wet surfaces; DLSS only on the final resolving camera. |
| Scene View | No SSR accumulation, exposure debug or DLSS. TAA follows URP; automatic exposure may use the configured fixed fallback. |
| Reflection | No opaque SSR/SSGI, contact or PCSS sampling, depth pyramid, relight, subsurface, wet surfaces or DLSS. Exposure is neutral and captured radiance stays scene-linear. |
| Preview | No IllusionRP screen-space lighting, per-object/area shadows, relighting, subsurface, wet surfaces, transparency extensions or post-processing work; relevant outputs are neutral. |
| Offscreen depth | No screen-space lighting pyramid, AO, SSR, SSGI, wet or water-reflection work; refraction is neutral. |
| Offscreen capture | Game camera explicitly submitted under [Offscreen Capture](offscreen-capture.md). |
| Probe bake capture | Only the capture chain, without unrelated IllusionRP effects. |

Pass instances may be shared between cameras; temporal contents must not be. Every camera establishes its own state and valid bindings before consumption.

## DLSS Super Resolution

When enabled, IllusionRP registers its own temporal upscaler separately from URP's built-in DLSS. URP owns the options, camera jitter and resolution selection. Quality presets request a fixed input resolution, with DLAA at native size. Custom scaling leaves the input size to the pipeline. Runtime configuration can override DLSS quality or exclude DLSS without editing the pipeline asset. Automatic selection uses the first supported entry in asset order. A requested upscaler must be supported, allowed and listed on the active asset; otherwise selection is automatic. Explicit spatial scaling bypasses all temporal upscalers. Selection is reapplied when the pipeline is recreated; a list with no usable entry leaves scaling to URP. The performance modes default to a network preset that honours the supplied exposure. URP owns the lifetime of each camera's upscaler context. Each eye has its own history, reset when the resolution, mode or preset changes or the camera requests a reset.

## DLSS Neural Rendering

This optional full-resolution stage replaces post-processed color using matching color, depth and motion inputs. It requires its backend/runtime on supported Windows DX12 configurations. Only final-resolving Game cameras with post-processing participate; HDR output, XR and unavailable backends bypass it with diagnostics.

Each camera owns its context. Size, configuration, camera cuts, projection changes or skipped work invalidate history; explicit reset affects all contexts. Initialization/dispatch failure preserves the input image. Input debug displays prepared inputs without evaluation.

Unity owns the input and output textures. In Unity's simulated single-threaded mode, the DX12 backend wraps the color, motion, depth and output textures once when creating the camera context. The context releases these wrappers before releasing the Unity textures. In other modes, a graphics callback binds the textures before the first dispatch without synchronizing the main thread. Input preparation, native dispatch and output resolve run in order on Unity's graphics queue for both real-time and offscreen cameras.

## Runtime switches

Runtime configuration is shared across renderers but is not serialized authoring state. Applications may drive it directly or through the optional console integration. Feature controls and debug views are distinct: one gates rendering work, the other visualizes results.

Debug rendering and panels are limited to Editor/development builds. Panels exist while renderer features are alive and reset consistently.

The timings panel measures the render markers used by the passes themselves. A CPU or GPU sample makes a pass active, even if the displayed duration rounds to zero. The sum of tracked GPU durations is distinct from the full render graph duration. Recording stops when the panel becomes inactive, and panel disposal releases its recorders.

## Lifecycle

Feature creation releases replaced resources, establishes renderer state and required resources, creates owned work and registers diagnostics. Missing required resources prevent a usable feature rather than leaving partially initialized consumers.

Camera-dependent settings are read during setup; settings that determine persistent allocation apply when the feature is recreated. Feature disposal releases passes, shared state, camera histories, contexts and subscriptions through their owners. Shared tables remain alive while referenced. Destroyed or long-inactive cameras release temporal state.
