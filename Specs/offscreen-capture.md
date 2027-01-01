# Offscreen Capture

| Field | Value |
|---|---|
| Version | 1.6.0 |
| Status | Living |
| Date | 2027-01-02 |

Offscreen capture produces one image from a Game camera explicitly submitted to a render target. The host controls framing, output extent and delivery. The renderer selects the work needed for that image without using realtime convergence or changing the source camera.

## Capture sequence

The host submits a stable view and scene pose at the requested output extent. The capture uses one final render. It first renders a preparation image only when one or more enabled consumers require previously rendered scene color. A renderer that declares history-color consumers without per-scene visibility information treats them as present. Screen-space indirect lighting, opaque and transparent reflection, and history-color materials share the same preparation image.

Preparation produces the scene color and any matching depth required by the final render. It includes the lighting, sky and transparent content needed in the source color and does not consume an uninitialized version of the image it prepares. The final render reads the explicit capture-local result. Static reprojection uses the matching preparation view and pose, independent of whether the host advances its update loop. Preparation provides scene radiance, not an iteratively converged solution for indirect lighting or reflection feedback.

The host may read the target after the final submission. Success requires that the selected work and its resource dependencies were submitted, not a temporal readiness estimate. A failed capture does not report a completed image or schedule extra renders in an attempt to converge.

## Capture rendering

The capture camera uses an unjittered projection and the requested render resolution, without temporal antialiasing or upscaling. [DLSS Neural Rendering](rendering-pipeline.md) runs on the final image when eligible, using the capture camera's own history reset on its first evaluation. It does not run during preparation or add submissions. Preparation and final shading use the same exposure. Capture uses an established source exposure when one is available, without advancing its adaptation, or meters the final image directly when there is no established value.

Ambient occlusion, contact shadows and soft shadows use current-image sampling. The soft-shadow spatial filter does not require temporal accumulation. Screen-space indirect diffuse uses independent directions and spatial filtering in the final render. Opaque reflection preserves the selected trace and reconstruction model without temporal blending. Transparent reflection uses the same prepared color without requiring a separate render.

Ray traced indirect lighting preserves the selected lighting model, resampling mode, signals and trace resolution. It initializes receiver history across the full tracing resolution before the first iteration. It traces a dense field at that resolution and runs multiple in-pass iterations on the static capture surface, advancing sample indices while reusing capture-local reservoirs, radiance cache state and denoiser history (or averaging raw samples when no denoiser is active). It runs during preparation when its lighting contributes to the color consumed by the final render, and the final render continues that capture-local history up to its target iteration budget without waiting across host frames. This capture policy applies to the raster and ray traced indirect-lighting paths, not to path-traced reference accumulation.

## Isolation

Only an explicit capture request applies the capture policy. A render target alone does not change a camera's policy. Capture overrides do not change project or Volume settings, the source camera's output or its temporal state. Capture submissions do not count as gaps in realtime ray tracing history. The renderer declares the producer and consumer of each capture resource. Capture state is retired on completion or failure. Its ray traced indirect lighting and denoiser allocations are released after the GPU completes their last use, without waiting for realtime history to expire or stalling the CPU.

Capture rendering is selected by camera policy and pass parameters. It does not add a capture variant to material shaders or an independent build-time keyword axis.
