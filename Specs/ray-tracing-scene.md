# Ray Tracing Scene

| Field | Value |
|---|---|
| Version | 1.5.0 |
| Status | Living |
| Date | 2026-12-25 |
| Related Specs | [Path Tracing](path-tracing.md), [Inline Ray Tracing](inline-ray-tracing.md), [Ray Traced Global Illumination](ray-traced-global-illumination.md), [Area Lights](area-lights.md), [Render Resources](render-resources.md), [Shader Variant Stripping](shader-variant-stripping.md) |

The ray tracing scene is the acceleration structure scene that [path tracing](path-tracing.md) and [ray traced global illumination](ray-traced-global-illumination.md) trace. Both consumers see the same instances, coverage, materials, lights and lighting environment, so RTGI traces the scene that path tracing renders.

## Ownership

One scene service per renderer feature owns the acceleration structure, the instance and material tables, emissive geometry, the collected lights with their rectangle light proxies, and the environment importance data. With the UnityRHI backend it also owns the scene resource table and the inline geometry and material records that tracing programs and compute work read ([Inline Ray Tracing](inline-ray-tracing.md)). It is a renderer-level service that either consumer can update; neither consumer depends on the other existing.

Consumer-specific state stays with its consumer. Accumulation, stable planes, Ray Reconstruction and the adaptive light sampling feedback that path tracing derives from its own camera outputs belong to path tracing; reservoirs, radiance caches and denoiser history belong to RTGI.

## Participation

The Path Tracing Volume's participation layers and directional light angular size define one participation configuration for both consumers. A renderer participates when it is an enabled mesh or skinned mesh renderer, active in its hierarchy, on a participation layer, with a ray tracing mode other than Off, and either saved with its scene or created by the pipeline itself, as rectangle light proxies are.

## Update

- **Once per rendering context.** Each participation configuration is built at most once per rendering context, by whichever consumer requests it first. Its LOD selection follows that first camera. Separate contexts, such as an offscreen render and a display render, can each update the scene in the same game frame.
- **Before raster culling.** A raster camera that consumes the scene requests it before URP culls the camera, because adding skinned renderers to the acceleration structure after the camera's shadow casters are culled invalidates that culling. Path tracing cameras cull no raster shadow casters and request it while the render graph records.
- **GPU build.** RTGI schedules the acceleration structure on the graphics queue before raster shadows. Only a camera that records a trace requests the build. Path tracing builds at trace time. Lighting preparation and deformed vertex copies stay with the trace.

## Lighting updates

The lighting environment follows the sky material and ambient source. The cubemap and gradient skies are independent of the sun, but edits to the cubemap contents, tint, exposure or orientation must reach the next trace. Procedural and untagged skies also follow changes to the sun. Directional lights still update independently of the sky.

RTGI light selection belongs to each camera. It may reuse an unchanged environment across views, but must account for the current punctual lights and their position relative to the camera frustum. Emissive triangles and rectangle proxies use current geometry and radiance. Path tracing updates its light history and feedback independently.

## Scene identity

Scene tracking, ordering and resource sharing use full Unity object identities. A material without overrides can share a record across renderers. Renderer overrides belong to that renderer, and slot overrides belong to that renderer and slot.

GPU instance indices and resource slots address the current tables, not Unity objects. Scattering group labels preserve group equality within the scene. Light history follows the light even when its table index changes.

## Material inputs

Ray tracing reports a missing material pass only for a material slot with a corresponding submesh.

Scalar optical inputs are read only from scalar material properties, with property-block overrides taking precedence. Vector properties used for unrelated surface effects do not supply a physical refractive index. Materials without a scalar optical input use the model default. An authored refractive index must remain finite and positive.

## Change tracking

A configuration finds its participating renderers with one scene scan, then follows engine change notifications for renderer participation, hierarchy, materials, property overrides and mesh data. Only affected renderers are read again, so per-frame cost follows the changes rather than the scene size. The acceleration structure is still culled every frame for transforms and LOD.

Scene loads and unloads arrive as renderer creation and destruction. Changes are retained however long a configuration goes without an update, so it never needs another full scan.

The scene state that path tracing accumulation and RTGI history validation compare advances when the tables change or when a referenced material's content changes. Rewriting a material or property override with identical values does not advance it. Mesh data written in place, such as simulated cloth, advances it only when the tables change.

## Lifetime and availability

The service exists when either path tracing or RTGI is enabled in the renderer settings and the device supports ray tracing. A configuration that no consumer has used for a short grace period is released; disposing the feature releases the service.

Build reachability of the scene support shaders follows [Shader Variant Stripping](shader-variant-stripping.md#resource-stripping).
