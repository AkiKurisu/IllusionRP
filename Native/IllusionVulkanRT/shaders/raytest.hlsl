// Spike shader: primary ray + shadow ray with inline ray queries, written to a storage image.
struct Params
{
    float4 camPos, camFwd, camRight, camUp, lightDir;
    uint2 size;
    uint2 pad;
};
[[vk::push_constant]] Params pc;
[[vk::binding(0, 0)]] RaytracingAccelerationStructure tlas;
[[vk::binding(1, 0)]] [[vk::image_format("rgba16f")]] RWTexture2D<float4> output;

float3 Hue(uint id)
{
    float h = frac(id * 0.61803398875);
    return saturate(abs(frac(h + float3(0, 2.0 / 3.0, 1.0 / 3.0)) * 6 - 3) - 1) * 0.7 + 0.3;
}

[numthreads(8, 8, 1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= pc.size))
        return;
    float2 uv = (id.xy + 0.5) / float2(pc.size) * 2 - 1;

    RayDesc ray;
    ray.Origin = pc.camPos.xyz;
    ray.Direction = normalize(pc.camFwd.xyz + uv.x * pc.camRight.xyz + uv.y * pc.camUp.xyz);
    ray.TMin = 0.01;
    ray.TMax = 10000;

    RayQuery<RAY_FLAG_FORCE_OPAQUE> q;
    q.TraceRayInline(tlas, RAY_FLAG_NONE, 0xFF, ray);
    q.Proceed();

    float3 color = lerp(float3(0.75, 0.8, 0.9), float3(0.25, 0.4, 0.7), saturate(ray.Direction.y * 2));
    if (q.CommittedStatus() == COMMITTED_TRIANGLE_HIT)
    {
        float3 p = ray.Origin + ray.Direction * q.CommittedRayT();
        float2 b = q.CommittedTriangleBarycentrics();
        float edge = min(min(b.x, b.y), 1 - b.x - b.y);

        RayDesc shadow;
        shadow.Origin = p - ray.Direction * 0.002;
        shadow.Direction = normalize(pc.lightDir.xyz);
        shadow.TMin = 0.002;
        shadow.TMax = 10000;
        RayQuery<RAY_FLAG_FORCE_OPAQUE | RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH> s;
        s.TraceRayInline(tlas, RAY_FLAG_NONE, 0xFF, shadow);
        s.Proceed();
        bool lit = s.CommittedStatus() != COMMITTED_TRIANGLE_HIT;

        color = Hue(q.CommittedInstanceID()) * (lit ? 1.0 : 0.25);
        color *= q.CommittedTriangleFrontFace() ? 1.0 : 0.6;
        color *= edge < 0.015 ? 0.5 : 1.0;
    }
    output[id.xy] = float4(color, 1);
}
