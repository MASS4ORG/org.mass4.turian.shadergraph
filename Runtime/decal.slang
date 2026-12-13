// Decal stage of a generated shader. The host draws each decal as the back faces of its world-space box, after the
// scene, with the scene depth resolved to one sample. The fragment rebuilds the surface point under the pixel from that
// depth, discards it outside the unit box, and blends the graph's albedo over the target by its opacity. Keep the push
// block in step with DecalPass in the Vulkan renderer.

[[vk::binding(0, 0)]] ConstantBuffer<GlobalUbo> ubo;
[[vk::binding(0, 1)]] Texture2D<float> sceneDepthTexture;

struct DecalPush {
    column_major float4x4 viewProjection; // vertex: world to clip
    column_major float4x4 localFromNdc;   // fragment: normalized device coordinates to decal local space
};

[[vk::push_constant]] ConstantBuffer<DecalPush> push;

struct DecalVertexInput {
    [[vk::location(0)]] float3 position; // world space, the box corner
};

struct DecalVertexOutput {
    float4 position : SV_Position;
};

[shader("vertex")]
DecalVertexOutput decalVsMain(DecalVertexInput input) {
    DecalVertexOutput output;
    output.position = mul(push.viewProjection, float4(input.position, 1.0));
    return output;
}

[shader("fragment")]
float4 decalPsMain(float4 fragCoord : SV_Position) : SV_Target0 {
    uint width;
    uint height;
    sceneDepthTexture.GetDimensions(width, height);

    float depth = sceneDepthTexture.Load(int3(int2(fragCoord.xy), 0));
    // Depth one is cleared background: no surface, so nothing to decorate.
    if (depth >= 1.0) discard;

    float2 ndc = float2(fragCoord.x / float(width), fragCoord.y / float(height)) * 2.0 - 1.0;
    float4 point = mul(push.localFromNdc, float4(ndc, depth, 1.0));
    float3 local = point.xyz / point.w;

    // Written so that NaN from a degenerate point fails the test and is discarded too.
    if (!(all(abs(local) <= 0.5))) discard;

    SurfaceValues surface = graphDecal(depth, local, ubo.timing.x);
    return float4(surface.albedo, surface.opacity);
}
