# Volumetric Fog

| Field | Value |
|---|---|
| Version | 1.6.0 |
| Status | Living |
| Date | 2027-01-02 |
| Related Specs | [Rendering Pipeline](rendering-pipeline.md), [Render Resources](render-resources.md), [World Scale](world-scale.md), [Transparency](transparency.md), [Precomputed Radiance Transfer](precomputed-radiance-transfer.md) |

Volumetric fog models participating media lighting inside the camera frustum using a frustum-aligned 3D voxel grid with temporal accumulation, producing resolution-decoupled scattering and front-to-back integration that both opaque and transparent surfaces consume.

## Enablement

Volumetric fog runs when the renderer capability, runtime configuration and active camera Volume all enable it with a positive fog distance and density.

Deferred cameras, orthographic cameras and offscreen capture seed passes skip volumetric fog. Clustered punctual light injection requires the Forward+ path. Without clustered local light data, only directional and ambient scattering contribute.

## Frame order and stages

Volumetric fog executes after opaque geometry and skybox rendering and before transparent rendering and automatic exposure:

1. **Conservative depth mask**: reduces opaque scene depth to a coarse furthest-depth mask with conservative dilation so empty depth slices behind opaque surfaces terminate integration early without clipping foreground silhouettes.
2. **Medium voxelization**: populates the 3D density volume from the active global medium description in constant, exponential height or 3D-texture mode.
3. **Volumetric lighting and integration**: evaluates directional, clustered punctual and indirect scattering per voxel, combines phase-weighted radiance with the previous frame's history through temporal reprojection, and integrates energy-conserving in-scattering and transmittance from near to far.
4. **Spatial filtering**: optionally smooths integrated slices in-plane into a separate transient 3D target to suppress low-resolution voxel aliasing without cross-group races.
5. **Opaque and skybox composition**: composites the integrated volume onto the camera color target in a fullscreen pass, resuming analytic distance attenuation beyond the volume extent.

The final integrated 3D volume is published globally after lighting or filtering so downstream transparent passes can evaluate fog at their own fragment depth.

## Lighting and medium

Global medium parameters are blended through the camera Volume stack, covering albedo, density mode, physical extinction density, height bounds, 3D density texture, phase anisotropy, light filter, light cookies, indirect multipliers, analytic fallback and froxel quality controls. Single-scattering preserves energy (`scattering = albedo * extinction`), and height fog decays exponentially to 0.1% of base density at maximum height.

- **Directional and punctual lights**: light categories are gated by the Volume light filter. Punctual lights participate opt-in through registered scene `VolumetricAdditionalLight` components carrying per-light scattering multiplier and shadow dimmer without transferring light ownership. An optional component on the main directional light overrides its multiplier and shadow dimmer.
- **Light cookies**: fog uses the current camera's light cookies, including on the first render of an offscreen capture.
- **Shadows**: directional cascades and punctual shadow maps are sampled with a view-aligned bias to limit self-shadowing across thin geometry.
- **Indirect lighting**: sky ambient lighting is convolved with the medium phase function. Optional probe-volume contribution adds diffuse indirect scattering from adaptive probe volumes or [precomputed radiance transfer](precomputed-radiance-transfer.md).
- **Area lights**: rectangle [area lights](area-lights.md) do not participate in raster volumetric scattering.

## Exposure, history and world scale

- **Pre-exposure**: integrated volumetric lighting is stored in the camera's pre-exposed light space, and temporal reprojection divides prior history by the previous frame's exposure before blending so exposure changes do not introduce flicker.
- **Per-camera 3D history**: each active camera owns a dedicated double-buffered 3D history sized to the voxel grid. History tracks the previous unjittered view-projection, camera origin and depth-slice distribution so dynamic render scaling and fog-distance changes reproject consistently. History resets on camera invalidation, grid capacity or slice-count changes, or when volumetric fog becomes inactive, and releases with the camera state.
- **Offscreen capture**: offscreen screenshot sessions skip per-camera 3D history allocation and evaluate 14 stratified hexagonal samples per voxel in-pass when temporal denoising is enabled.
- **Projection**: voxelization, lighting and history use the same unjittered perspective projection, including physical camera lens shift. Depth samples follow the projected rays even when grid dimensions are rounded.
- **Radial depth consistency**: voxel slice encoding, temporal reprojection and surface lookup all measure distance along the view ray from the camera origin rather than planar eye depth, keeping scattering aligned across wide fields of view.
- **World Scale**: authored reach distance and vertical heights are scaled into world units while physical extinction, density cutoff and 3D texture tiling are scaled inversely under [World Scale](world-scale.md) so optical depth and in-scattering remain energy-invariant.

## Transparency

Transparent materials consume the published 3D volume per fragment at their own radial distance and combine in-scattering and transmittance according to their blend mode. When volumetric fog is inactive, transparent materials fall back to standard distance fog without reading stale volume data.
