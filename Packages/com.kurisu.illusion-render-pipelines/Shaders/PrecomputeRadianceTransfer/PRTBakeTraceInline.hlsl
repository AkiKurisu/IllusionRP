#ifndef PRT_BAKE_TRACE_INLINE_INCLUDED
#define PRT_BAKE_TRACE_INLINE_INCLUDED

// The rays of PRTBakeTrace.raytrace for inline ray tracing, where there are no hit groups or per-instance culling: every
// candidate triangle comes back to the ray query loop, which applies the cull mode, solidity and coverage of its geometry.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/PathTracing/Inline/PathTracingInline.hlsl"
#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/PrecomputeRadianceTransfer/ProbeVolume.hlsl"

#define PRT_BAKE_GEOMETRY_SOLID 0x1
#define PRT_BAKE_GEOMETRY_ANY_HIT 0x2
#define PRT_BAKE_CULL_FRONT 1

RaytracingAccelerationStructure SceneBVH;
StructuredBuffer<float4> _PRTBakeProbes;
StructuredBuffer<float4> _PRTBakeDirections;
StructuredBuffer<float2> _PRTBakeBiases; // geometry bias, ray origin bias
StructuredBuffer<uint4> _PRTBakeInstances; // rendering layers, object layer mask, first geometry
StructuredBuffer<uint2> _PRTBakeGeometries; // material key, flags | cull mode << 2
RWStructuredBuffer<PRTCaptureSample> _PRTBakeSamples;
RWStructuredBuffer<float4> _PRTBakePlacements;
uint _PRTBakeSampleCount;
float _PRTBakeConeSpread;
float _PRTBakeSearchDistance;

static const uint PRTBakePlacementDirectionCount = 26;
static const uint PRTBakePlacementSteps = 4;

struct PRTBakeHit
{
    bool valid;
    bool frontFacing;
    float t;
    uint instance;
    uint materialKey;
    IllusionPathPayload surface;
};

// solidOnly: only closed, opaque geometry, without coverage. A material that culls front faces has its facing swapped, as
// its instance has on D3D12.
PRTBakeHit PRTBakeTrace(float3 origin, float3 direction, float tMin, float tMax, bool solidOnly, bool cullBackFaces, uint seed)
{
    RayDesc ray;
    ray.Origin = origin;
    ray.Direction = direction;
    ray.TMin = tMin;
    ray.TMax = tMax;
    PRTBakeHit result = (PRTBakeHit)0;
    result.surface = PathTracingCreatePayload(PT_RAY_SCATTER, seed, 0.0, _PRTBakeConeSpread);

    RayQuery<RAY_FLAG_NONE> query;
    query.TraceRayInline(SceneBVH, RAY_FLAG_FORCE_NON_OPAQUE, 0xFF, ray);
    g_PathTracingInline.rayOrigin = ray.Origin;
    g_PathTracingInline.rayDirection = ray.Direction;
    while (query.Proceed())
    {
        if (query.CandidateType() != CANDIDATE_NON_OPAQUE_TRIANGLE)
            continue;
        uint2 geometry = _PRTBakeGeometries[_PRTBakeInstances[query.CandidateInstanceID()].z + query.CandidateGeometryIndex()];
        uint cull = geometry.y >> 2;
        bool front = query.CandidateTriangleFrontFace() != (cull == PRT_BAKE_CULL_FRONT);
        if (solidOnly && (geometry.y & PRT_BAKE_GEOMETRY_SOLID) == 0)
            continue;
        if (cullBackFaces && cull != 0 && !front)
            continue;
        if (!solidOnly && (geometry.y & PRT_BAKE_GEOMETRY_ANY_HIT) != 0)
        {
            g_PathTracingInline.instanceID = query.CandidateInstanceID();
            g_PathTracingInline.instanceIndex = query.CandidateInstanceIndex();
            g_PathTracingInline.primitiveIndex = query.CandidatePrimitiveIndex();
            g_PathTracingInline.geometryIndex = query.CandidateGeometryIndex();
            g_PathTracingInline.hitKind = front ? HIT_KIND_TRIANGLE_FRONT_FACE : HIT_KIND_TRIANGLE_BACK_FACE;
            g_PathTracingInline.objectToWorld = query.CandidateObjectToWorld3x4();
            g_PathTracingInline.worldToObject = query.CandidateWorldToObject3x4();
            g_PathTracingInline.t = query.CandidateTriangleRayT();
            AttributeData attributes;
            attributes.barycentrics = query.CandidateTriangleBarycentrics();
            uint evaluator = PathTracingInlineLoadGeometry(g_PathTracingInline.instanceID, g_PathTracingInline.geometryIndex);
            if (evaluator != PT_INLINE_NO_EVALUATOR)
            {
#if defined(ILLUSION_INLINE_MODULES)
                if (!PathTracingInlineCoverage(evaluator, g_PathTracingInline, result.surface, attributes))
                    continue;
#else
                if (!PathTracingInlineEvaluateAnyHit(evaluator, result.surface, attributes))
                    continue;
#endif
            }
        }
        query.CommitNonOpaqueTriangleHit();
    }
    if (query.CommittedStatus() != COMMITTED_TRIANGLE_HIT)
        return result;

    PathTracingInlineHit hit;
    hit.instanceID = query.CommittedInstanceID();
    hit.instanceIndex = query.CommittedInstanceIndex();
    hit.primitiveIndex = query.CommittedPrimitiveIndex();
    hit.geometryIndex = query.CommittedGeometryIndex();
    hit.t = query.CommittedRayT();
    hit.barycentrics = query.CommittedTriangleBarycentrics();
    hit.objectToWorld = query.CommittedObjectToWorld3x4();
    hit.worldToObject = query.CommittedWorldToObject3x4();
    uint2 committed = _PRTBakeGeometries[_PRTBakeInstances[hit.instanceID].z + hit.geometryIndex];
    result.valid = true;
    result.frontFacing = query.CommittedTriangleFrontFace() != ((committed.y >> 2) == PRT_BAKE_CULL_FRONT);
    result.t = hit.t;
    result.instance = hit.instanceID;
    result.materialKey = committed.x;
    hit.hitKind = result.frontFacing ? HIT_KIND_TRIANGLE_FRONT_FACE : HIT_KIND_TRIANGLE_BACK_FACE;
    PathTracingInlineShadeHit(SceneBVH, hit, ray, result.surface);
    return result;
}

// One ray per probe (y) and table direction (x); the hit's material evaluator supplies the diffuse surface.
void PRTBakeCapture(uint2 index)
{
    float3 origin = _PRTBakeProbes[index.y].xyz;
    float3 direction = _PRTBakeDirections[index.x].xyz;
    PRTBakeHit hit = PRTBakeTrace(origin, direction, 0.001, 1e30, false, true, index.y * _PRTBakeSampleCount + index.x);

    PRTCaptureSample result = (PRTCaptureSample)0;
    if (!hit.valid)
    {
        result.flags = 1;
        result.position = origin + direction;
    }
    else
    {
        // Two-sided surfaces report the normal of the side the probe sees.
        float3 normal = PathTracingUnpackNormal(hit.surface.normalShading);
        float3 vertexNormal = PathTracingUnpackNormal(hit.surface.normalVertex);
        if (dot(normal, vertexNormal) * (PathTracingHasSurfaceFlag(hit.surface, PT_SURFACE_FRONT_FACING) ? 1.0 : -1.0) < 0.0)
            normal = -normal;
        uint4 instance = _PRTBakeInstances[hit.instance];
        result.position = origin + direction * hit.t;
        result.normal = normal;
        result.albedo = PathTracingUnpackHalf4(hit.surface.diffuseOpacity).rgb;
        result.renderingLayerMask = instance.x;
        result.objectLayerMask = instance.y;
        result.materialKey = hit.materialKey;
    }
    _PRTBakeSamples[index.y * _PRTBakeSampleCount + index.x] = result;
}

float3 PRTBakePlacementDirection(uint index)
{
    uint cell = index < 13 ? index : index + 1;
    return normalize(float3(int(cell / 9) - 1, int(cell / 3 % 3) - 1, int(cell % 3) - 1));
}

// Pushes a probe out of solid geometry: a probe that sees more back faces than front faces is inside, and moves
// past the nearest back face. xyz: offset from the nominal position, w: 1 when the probe ends outside.
void PRTBakePlacement(uint2 index)
{
    uint probe = index.x;
    float2 bias = _PRTBakeBiases[probe];
    float3 position = _PRTBakeProbes[probe].xyz;
    float3 current = position;
    float4 result = float4(0.0, 0.0, 0.0, 0.0);
    for (uint step = 0; step < PRTBakePlacementSteps; step++)
    {
        uint front = 0, back = 0;
        float nearest = 1e30;
        float3 exitPosition = current;
        for (uint i = 0; i < PRTBakePlacementDirectionCount; i++)
        {
            float3 direction = PRTBakePlacementDirection(i);
            float3 origin = current - direction * bias.y;
            PRTBakeHit hit = PRTBakeTrace(origin, direction, 1e-6, 1e30, true, false, 0);
            if (!hit.valid)
                continue;
            bool frontFacing = hit.frontFacing;
            // A coplanar front face wins over the nearest back face, so solids resting on each other open no exit.
            if (!frontFacing)
                frontFacing = PRTBakeTrace(origin, direction, 1e-6, hit.t * (1.0 + 1e-4) + 1e-4, true, true, 0).valid;
            if (frontFacing)
            {
                front++;
                continue;
            }
            back++;
            if (hit.t < nearest)
            {
                nearest = hit.t;
                exitPosition = origin + direction * hit.t + PathTracingUnpackNormal(hit.surface.normalFace) * bias.x;
            }
        }
        result.xyz = current - position;
        if (back <= front)
        {
            result.w = 1.0;
            break;
        }
        float3 exitOffset = exitPosition - position;
        if (dot(exitOffset, exitOffset) > _PRTBakeSearchDistance * _PRTBakeSearchDistance)
            break;
        current = exitPosition;
        result.xyz = current - position;
    }
    _PRTBakePlacements[probe] = result;
}

#endif
