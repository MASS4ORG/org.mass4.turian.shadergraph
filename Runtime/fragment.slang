// Fragment stages of every generated surface. The graph's surface values replace the material's sampled values, and the
// engine's shadeSurface lights them, so a generated surface looks like a standard one.

struct PbrMaterial {
    float4 baseColorFactor;
    float4 emissiveFactor; // xyz emissive, w padding
    float metallicFactor;
    float roughnessFactor;
    float occlusionStrength;
    float flipGreenChannel;
    float4 alpha;          // x = mask cutoff, 0 = never discard; y = 1 when the material is blended
};

[[vk::binding(0, 1)]] ConstantBuffer<PbrMaterial> mat;

// Mask materials cut out below the cutoff before any lighting; other modes carry zero and never discard.
SurfaceValues evaluateSurface(FragmentInput input, float3 normal) {
    SurfaceValues surface = graphSurface(input.fragUv, input.fragPosWorld, normal, ubo.timing.x);
    if (mat.alpha.x > 0.0 && surface.opacity < mat.alpha.x) discard;
    surface.roughness = clamp(surface.roughness, 0.04, 1.0);
    return surface;
}

[shader("fragment")]
float4 psMain(FragmentInput input) : SV_Target0 {
    float3 normal = normalize(input.fragNormalWorld);
    SurfaceValues values = evaluateSurface(input, normal);
    bool blended = mat.alpha.y > 0.5;

    Surface surface;
    surface.position = input.fragPosWorld;
    surface.geometricNormal = normal;
    surface.normal = normal;
    surface.albedo = values.albedo * input.fragColor;
    surface.metallic = values.metallic;
    surface.roughness = values.roughness;
    surface.occlusion = 1.0;
    surface.emissive = values.emissive;
    surface.layerMask = input.fragLayerMask;
    surface.pixel = input.pixel.xy;
    surface.screenSpace = !blended;
    surface.steps = values.steps;

    // Linear HDR; the renderer tone maps the finished scene. Alpha is the target's coverage.
    return float4(shadeSurface(surface), blended ? values.opacity : 1.0);
}

// The stage of the geometry prepass (oct normal in rg, roughness in b) and of masked shadow maps, which only need the
// discard. Keep the output in step with prepass.slang.
[shader("fragment")]
float4 depthPsMain(FragmentInput input) : SV_Target0 {
    float3 normal = normalize(input.fragNormalWorld);
    SurfaceValues values = evaluateSurface(input, normal);
    return float4(octEncode(normal) * 0.5 + 0.5, values.roughness, 0.0);
}
