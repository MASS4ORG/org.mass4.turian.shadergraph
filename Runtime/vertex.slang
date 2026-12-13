// Vertex stage of a generated shader whose graph moves vertices. It is the standard vertex shader with the graph's
// offset, a world-space displacement, added before the view transform. Normals keep their unmoved direction. Keep the
// transform and the outputs in step with standardShader.slang.

[[vk::binding(0, 0)]] ConstantBuffer<GlobalUbo> ubo;
[[vk::binding(0, 2)]] StructuredBuffer<InstanceData> instances;

struct VertexInput {
    [[vk::location(0)]] float3 position;
    [[vk::location(1)]] float3 color;
    [[vk::location(2)]] float3 normal;
    [[vk::location(3)]] float2 uv;
    [[vk::location(4)]] float4 tangent;
};

struct VertexOutput {
    [[vk::location(0)]] float3 fragColor;
    [[vk::location(1)]] float3 fragPosWorld;
    [[vk::location(2)]] float3 fragNormalWorld;
    [[vk::location(3)]] float2 fragUv;
    [[vk::location(4)]] float3 fragTangentWorld;
    [[vk::location(5)]] float3 fragBitangentWorld;
    [[vk::location(6)]] nointerpolation float4 fragInstanceColor;
    [[vk::location(7)]] nointerpolation float4 fragCustomData;
    [[vk::location(8)]] nointerpolation uint fragLayerMask;
    float4 position : SV_Position;
};

// Direction transform by the upper 3x3 of a 4x4, equal to GLSL mat3(m) * v.
float3 transformDirection(float4x4 m, float3 v) {
    return mul(m, float4(v, 0.0)).xyz;
}

[shader("vertex")]
VertexOutput vsMain(VertexInput input, uint instanceIndex : SV_VulkanInstanceID) {
    // gl_InstanceIndex equivalent: includes the draw's first instance. Plain SV_InstanceID does not (it is relative).
    InstanceData inst = instances[instanceIndex];

    VertexOutput output;
    float4 positionWorld = mul(inst.model, float4(input.position, 1.0));
    float3 normalWorld = normalize(transformDirection(inst.normal, input.normal));
    positionWorld.xyz += graphOffset(input.uv, positionWorld.xyz, normalWorld, ubo.timing.x);
    output.position = mul(ubo.projection, mul(ubo.view, positionWorld));

    output.fragNormalWorld = normalWorld;

    // Geometry without tangents carries a zero tangent; normalizing it would produce NaN.
    float3 tangentWorld = transformDirection(inst.normal, input.tangent.xyz);
    float tangentLength = length(tangentWorld);
    output.fragTangentWorld = tangentLength > 1e-6 ? tangentWorld / tangentLength : float3(0.0);
    output.fragBitangentWorld = cross(output.fragNormalWorld, output.fragTangentWorld) * input.tangent.w;

    output.fragPosWorld = positionWorld.xyz;
    output.fragUv = input.uv;
    output.fragColor = input.color;
    output.fragInstanceColor = inst.color;
    output.fragCustomData = inst.custom;
    output.fragLayerMask = asuint(inst.normal[3][3]);
    return output;
}
