# Render Resources

| Field | Value |
|---|---|
| Version | 1.4.6 |
| Status | Living |
| Date | 2026-12-23 |
| Related Specs | [Rendering Pipeline](rendering-pipeline.md), [Area Lights](area-lights.md), [Ray Tracing Scene](ray-tracing-scene.md) |

IllusionRP resources connect producers, material consumers and temporal rendering. [Rendering Pipeline](rendering-pipeline.md) owns frame order; feature specifications own the meaning of their outputs.

## Resource classes

| Resource | Ownership and lifetime |
|---|---|
| URP frame data | URP owns camera attachments and frame handles. IllusionRP declares access and replaces published handles only at an explicit pipeline boundary. |
| Transient intermediates | Owned by one recorded feature chain and released with the frame. |
| Renderer-level targets | Owned by the allocating pass or renderer data, reused across sequential cameras and resized to the current target. They are not history. |
| Per-camera history | Belongs exclusively to one camera and survives only while valid for that camera. Allocation, lookup and release use the same full camera identity. |
| Persistent tables and atlases | Owned by the producing feature; shared tables have shared lifetime ownership. |
| Global publication | Exposes an output to shaders without transferring ownership or establishing execution dependencies. |

## Pipeline resources

The renderer resource asset references the shaders, lookup textures and meshes required by its features so builds include them. Resources found indirectly must still have an explicit inclusion path. Development-only resources remain separate from runtime requirements.

## Shared resources

| Output | Producer → consumers |
|---|---|
| Forward GBuffer and camera normals | Material prepass → ambient occlusion, SSR, SSGI and denoisers. Wet surfaces update the same surface description before those consumers. |
| Opaque depth pyramid | Opaque camera depth → screen-space traces and depth history. Transparent proxy depth never becomes its source. |
| Ambient occlusion | The AO producer publishes final visibility as a render-graph global texture. Material draws that read it keep the result live across intervening passes, including contact shadow denoising. |
| SSR lighting | Opaque SSR, then [ray traced global illumination](ray-traced-global-illumination.md#output-and-composition) specular merged into its remainder → opaque materials; transparent SSR replaces the published result before transparent materials. |
| Indirect diffuse | SSGI, or [ray traced global illumination](ray-traced-global-illumination.md) in its place → eligible material lighting. |
| Screen-space shadow visibility | Shadow production and filtering → opaque lighting. See [Per-Object Shadows](directional-per-object-shadows.md). |
| Subsurface lighting | Split diffuse lighting and scattering → Skin composition. |
| Color pyramid | Camera color after transparents → subsequent-frame reflection and indirect-light consumers. |
| Exposure | Fixed or automatic exposure → lighting and post-processing, with isolated camera history. |
| Material lookup tables | Persistent lighting tables → material families. |
| Area light set, shadow atlas and cookies | Per-camera [area light](area-lights.md) producer → Forward material lighting. |
| Ray tracing scene | Renderer-level [scene service](ray-tracing-scene.md) → path tracing and ray traced global illumination. |
| Wet mask and coverage | Registered volumes → wet surface response and screen-space surface updates. |
| Transparent depth, refraction and water data | [Transparency](transparency.md) → transparent material and composition stages. |
| PRT publication | Committed relighting → material sampling; transport residency and camera publication are separate lifetimes. See [PRT](precomputed-radiance-transfer.md). |

Producer and consumer must agree on resource meaning, coordinate space and encoding. Internal scratch formats and buffer layouts belong to source code, not this specification.

Host shadow state is read through a compile-time typed bridge within its owning assembly. Per-camera receiver updates and PRT shadow reuse do not perform reflective member access or boxed value reads. Shadow arrays remain host-owned and are read without copying.

## Depth

- Opaque effects pair depth with matching opaque normals, motion and visibility. Their pyramid is built from resolved opaque depth before transparent depth is added and remains single-sampled even when the camera uses MSAA.
- Screen-space shadows and subsurface scattering retain the pre-transparent depth when a transparent depth chain exists.
- Transparent post-depth is published only at the boundary defined by [Transparency](transparency.md).
- Replacing camera depth updates both frame data and shader publication; neither may refer to a different surface set.

## Render graph declarations

Every producer and consumer declares actual texture, attachment, buffer and renderer-list access, including resources sampled indirectly through materials or global bindings. Persistent resources are imported with the same explicit dependencies as transients.

Publication, history writes and other externally visible effects must survive graph culling. Multi-step effects pass their outputs through a declared dependency chain; global state does not substitute for ordering or synchronization.

When subpixel morphological antialiasing is selected, the color published by volumetric fog must support the attachment properties used to derive its stencil target. The fog's internal compute work remains independent of this output requirement.

## Disabled state

A disabled feature publishes its defined neutral input or disables its consumer mode. SSR and refraction use black; area lights use an empty light set; PRT uses an empty publication; wet state resets for every camera. A previous camera's result is never a fallback.

Reflection cameras do not build an opaque depth pyramid. They skip screen-space ambient occlusion and publish full visibility instead of sampling another camera's result. They use neutral exposure and own no exposure history. On a post-processing history reset, automatic exposure starts from neutral exposure and adjusts the current camera color consistently. Earlier results may be retained only as explicitly supported, valid history.

## History

Color, exposure, SSR, SSGI, ray traced global illumination, depth/normal and screen-space shadow histories are isolated per camera. Each consumer owns readiness, reprojection validity and invalidation on allocation, camera cuts, skipped work or incompatible configuration.

History sizing follows the camera target; shrinking resets storage to the new size. Frame-local readiness is reset without pretending persistent contents are newly produced. First-frame and post-processing resets cannot reproject through an unrelated previous camera state. Sampling must not introduce read-write feedback within a frame.

Temporal readiness reporting distinguishes missing camera state, warmup and invalid histories. Its result does not imply that exposure adaptation or every other history source has converged. Camera destruction, prolonged inactivity and renderer disposal release history. [Offscreen Capture](offscreen-capture.md) defines the lifetime of the capture-local color input.

Half-resolution SSGI covers every two-by-two pixel block, including partial blocks at the right and bottom edges. Both denoising histories match the signal extent. A stationary sample reprojects to its own texel center, and a viewport size change invalidates both histories.

### History color

Previous color is selected from the first valid source: the camera color pyramid for Game/Scene View cameras, URP TAA history, explicitly requested history color, then URP opaque color. With no valid source it is black. A camera that did not generate a pyramid cannot inherit another camera's mip availability.

## Global constants

Every camera establishes its own camera transforms, reprojection state, exposure, lighting controls and [world-scale conversion](world-scale.md). Current and previous transforms refer to the same camera; reset frames use the current transform as their previous state.

Global publication is a producer/consumer contract, not resource ownership. CPU and shader representations must remain consistent without duplicating their field layouts here.

## Asynchronous work

Compute paths require renderer preference, runtime permission and device support. Any asynchronous producer must synchronize through declared resource dependencies, never through global publication alone.

## Release

In the Editor, a feature releases its passes and subscriptions when Unity disables it, even if URP initialized it on an inactive asset without constructing a renderer. URP releases global constant buffers at pipeline shutdown. Recreating or disposing of a feature must not invalidate another renderer's bindings.

The allocator owns release of persistent targets, buffers, materials, native storage and subscriptions. Renderer disposal releases camera states and neutral resources. Camera-specific backend contexts are released with their camera or backend. Pending asynchronous work remains owned until completion and cannot access disposed state.
