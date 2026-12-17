#ifndef ILLUSION_PATH_TRACING_INLINE_TRAVERSAL_INCLUDED
#define ILLUSION_PATH_TRACING_INLINE_TRAVERSAL_INCLUDED

uint PathTracingInlineLoadGeometry(uint instanceID, uint geometryIndex)
{
    uint first = _PathTracingInlineInstanceGeometries[instanceID];
    if (first == PT_INLINE_NO_EVALUATOR)
        return PT_INLINE_NO_EVALUATOR;
    g_PathTracingInlineGeometry = _PathTracingInlineGeometries[first + geometryIndex];
    g_PathTracingInlineMaterialBase = g_PathTracingInlineGeometry.materialData;
    return g_PathTracingInlineGeometry.evaluator;
}

struct PathTracingInlineHit
{
    uint instanceID;
    uint instanceIndex;
    uint primitiveIndex;
    uint geometryIndex;
    uint hitKind;
    float t;
    float2 barycentrics;
    float3x4 objectToWorld;
    float3x4 worldToObject;
};

void PathTracingInlineSetHit(PathTracingInlineHit hit, RayDesc ray, out AttributeData attributes)
{
    g_PathTracingInline.rayOrigin = ray.Origin;
    g_PathTracingInline.rayDirection = ray.Direction;
    g_PathTracingInline.instanceID = hit.instanceID;
    g_PathTracingInline.instanceIndex = hit.instanceIndex;
    g_PathTracingInline.primitiveIndex = hit.primitiveIndex;
    g_PathTracingInline.geometryIndex = hit.geometryIndex;
    g_PathTracingInline.hitKind = hit.hitKind;
    g_PathTracingInline.objectToWorld = hit.objectToWorld;
    g_PathTracingInline.worldToObject = hit.worldToObject;
    g_PathTracingInline.t = hit.t;
    attributes.barycentrics = hit.barycentrics;
}

#if defined(ILLUSION_INLINE_CALLABLES)
#undef TraceRay
void PathTracingInlineInvokeMaterial(RaytracingAccelerationStructure accelerationStructure, uint evaluator, RayDesc ray,
    inout IllusionPathPayload payload, AttributeData attributes, uint coherenceHint, uint coherenceHintBits)
{
    PathTracingInlineCall call;
    call.state = g_PathTracingInline;
    call.payload = payload;
    call.attributes = attributes;
    call.evaluator = evaluator;
    call.accepted = 0;
    CallShader(PT_INLINE_MATERIAL_CALLABLE + evaluator, call);
    payload = call.payload;
}

bool PathTracingInlineCoverage(uint evaluator, PathTracingInlineHitState state, inout IllusionPathPayload payload, AttributeData attributes)
{
    PathTracingInlineCall call;
    call.state = state;
    call.payload = payload;
    call.attributes = attributes;
    call.evaluator = evaluator;
    call.accepted = 0;
    CallShader(PT_INLINE_COVERAGE_CALLABLE, call);
    payload = call.payload;
    return call.accepted != 0;
}
#define TraceRay(accelerationStructure, rayFlags, instanceMask, hitGroupOffset, hitGroupStride, missIndex, ray, payload) \
    PathTracingInlineTraceRay(accelerationStructure, rayFlags, instanceMask, ray, payload)
#elif defined(ILLUSION_INLINE_MODULES)
#undef TraceRay
void PathTracingInlineInvokeMaterial(RaytracingAccelerationStructure accelerationStructure, uint evaluator, RayDesc ray,
    inout IllusionPathPayload payload, AttributeData attributes, uint coherenceHint, uint coherenceHintBits)
{
    ray.TMax = g_PathTracingInline.t;
    NvHitObject hitObject;
    NvMakeHitWithRecordIndex(evaluator, accelerationStructure,
        g_PathTracingInline.instanceIndex, g_PathTracingInline.geometryIndex, g_PathTracingInline.primitiveIndex,
        g_PathTracingInline.hitKind, ray, attributes, hitObject);
    NvReorderThread(hitObject, coherenceHint, coherenceHintBits);
    NvInvokeHitObject(accelerationStructure, hitObject, payload);
}

bool PathTracingInlineCoverage(uint evaluator, PathTracingInlineHitState state, inout IllusionPathPayload payload, AttributeData attributes);
#define TraceRay(accelerationStructure, rayFlags, instanceMask, hitGroupOffset, hitGroupStride, missIndex, ray, payload) \
    PathTracingInlineTraceRay(accelerationStructure, rayFlags, instanceMask, ray, payload)
#endif

bool PathTracingInlineTraceHit(RaytracingAccelerationStructure accelerationStructure, uint rayFlags, uint instanceMask,
    RayDesc ray, inout IllusionPathPayload payload, out PathTracingInlineHit hit)
{
    hit = (PathTracingInlineHit)0;
    RayQuery<RAY_FLAG_NONE> query;
    query.TraceRayInline(accelerationStructure, rayFlags, instanceMask, ray);
    g_PathTracingInline.rayOrigin = ray.Origin;
    g_PathTracingInline.rayDirection = ray.Direction;
    while (query.Proceed())
    {
        if (query.CandidateType() != CANDIDATE_NON_OPAQUE_TRIANGLE)
            continue;
        g_PathTracingInline.instanceID = query.CandidateInstanceID();
        g_PathTracingInline.instanceIndex = query.CandidateInstanceIndex();
        g_PathTracingInline.primitiveIndex = query.CandidatePrimitiveIndex();
        g_PathTracingInline.geometryIndex = query.CandidateGeometryIndex();
        g_PathTracingInline.hitKind = query.CandidateTriangleFrontFace() ? HIT_KIND_TRIANGLE_FRONT_FACE : HIT_KIND_TRIANGLE_BACK_FACE;
        g_PathTracingInline.objectToWorld = query.CandidateObjectToWorld3x4();
        g_PathTracingInline.worldToObject = query.CandidateWorldToObject3x4();
        g_PathTracingInline.t = query.CandidateTriangleRayT();
        AttributeData attributes;
        attributes.barycentrics = query.CandidateTriangleBarycentrics();
        uint evaluator = PathTracingInlineLoadGeometry(g_PathTracingInline.instanceID, g_PathTracingInline.geometryIndex);
        bool accepted = true;
        if (evaluator != PT_INLINE_NO_EVALUATOR)
        {
#if defined(ILLUSION_INLINE_MODULES)
            accepted = PathTracingInlineCoverage(evaluator, g_PathTracingInline, payload, attributes);
#else
            accepted = PathTracingInlineEvaluateAnyHit(evaluator, payload, attributes);
#endif
        }
        if (accepted)
        {
            query.CommitNonOpaqueTriangleHit();
            if ((rayFlags & RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH) != 0)
                query.Abort();
        }
    }

    if (query.CommittedStatus() != COMMITTED_TRIANGLE_HIT)
    {
        payload.hitT = PT_MISS_T;
        return false;
    }
    hit.instanceID = query.CommittedInstanceID();
    hit.instanceIndex = query.CommittedInstanceIndex();
    hit.primitiveIndex = query.CommittedPrimitiveIndex();
    hit.geometryIndex = query.CommittedGeometryIndex();
    hit.hitKind = query.CommittedTriangleFrontFace() ? HIT_KIND_TRIANGLE_FRONT_FACE : HIT_KIND_TRIANGLE_BACK_FACE;
    hit.t = query.CommittedRayT();
    hit.barycentrics = query.CommittedTriangleBarycentrics();
    hit.objectToWorld = query.CommittedObjectToWorld3x4();
    hit.worldToObject = query.CommittedWorldToObject3x4();
    return true;
}

void PathTracingInlineShadeHit(RaytracingAccelerationStructure accelerationStructure, PathTracingInlineHit hit, RayDesc ray,
    inout IllusionPathPayload payload, uint coherenceHint = 0, uint coherenceHintBits = 0)
{
    AttributeData attributes;
    PathTracingInlineSetHit(hit, ray, attributes);
    uint evaluator = PathTracingInlineLoadGeometry(hit.instanceID, hit.geometryIndex);
    if (evaluator == PT_INLINE_NO_EVALUATOR)
        return;
#if defined(ILLUSION_INLINE_MODULES)
    PathTracingInlineInvokeMaterial(accelerationStructure, evaluator, ray, payload, attributes, coherenceHint, coherenceHintBits);
#else
    PathTracingInlineEvaluateClosestHit(evaluator, payload, attributes);
#endif
}

void PathTracingInlineTraceRay(RaytracingAccelerationStructure accelerationStructure, uint rayFlags, uint instanceMask,
    RayDesc ray, inout IllusionPathPayload payload)
{
    PathTracingInlineHit hit;
    if (PathTracingInlineTraceHit(accelerationStructure, rayFlags, instanceMask, ray, payload, hit)
        && (rayFlags & RAY_FLAG_SKIP_CLOSEST_HIT_SHADER) == 0)
        PathTracingInlineShadeHit(accelerationStructure, hit, ray, payload);
}

#endif
