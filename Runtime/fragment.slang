// Fragment stage of every generated surface. The graph's surface values replace the material's sampled values, and the
// same PBR lighting as standardShader.slang shades them. Keep the lighting in step with that file.

struct PbrMaterial {
    float4 baseColorFactor;
    float4 emissiveFactor; // xyz emissive, w padding
    float metallicFactor;
    float roughnessFactor;
    float occlusionStrength;
    float flipGreenChannel;
    float4 alpha;          // x = mask cutoff, 0 = never discard; y = 1 when the material is blended
};

[[vk::binding(0, 0)]] ConstantBuffer<GlobalUbo> ubo;
[[vk::binding(0, 1)]] ConstantBuffer<PbrMaterial> mat;

float3 fresnelSchlick(float cosTheta, float3 F0) {
    return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

float distributionGGX(float3 N, float3 H, float roughness) {
    float a = roughness * roughness;
    float a2 = a * a;
    float NdotH = max(dot(N, H), 0.0);
    float NdotH2 = NdotH * NdotH;
    float denom = NdotH2 * (a2 - 1.0) + 1.0;
    return a2 / (PI * denom * denom);
}

float geometrySchlickGGX(float NdotV, float roughness) {
    // Direct-lighting remapping (k = (r+1)^2 / 8).
    float r = roughness + 1.0;
    float k = (r * r) / 8.0;
    return NdotV / (NdotV * (1.0 - k) + k);
}

float geometrySmith(float3 N, float3 V, float3 L, float roughness) {
    return geometrySchlickGGX(max(dot(N, V), 0.0), roughness)
         * geometrySchlickGGX(max(dot(N, L), 0.0), roughness);
}

// One Cook-Torrance evaluation, shared by every light type. steps > 0 quantizes the diffuse term into bands.
float3 shade(float3 N, float3 V, float3 L, float3 albedo, float metallic, float roughness, float3 F0, float3 radiance,
             float steps) {
    float3 H = normalize(V + L);

    float NDF = distributionGGX(N, H, roughness);
    float G = geometrySmith(N, V, L, roughness);
    float3 F = fresnelSchlick(max(dot(H, V), 0.0), F0);

    float3 numerator = NDF * G * F;
    float denom = 4.0 * max(dot(N, V), 0.0) * max(dot(N, L), 0.0) + 1e-4;
    float3 specular = numerator / denom;

    float3 kS = F;
    float3 kD = (float3(1.0) - kS) * (1.0 - metallic);

    float NdotL = max(dot(N, L), 0.0);
    if (steps > 0.5) NdotL = floor(NdotL * steps) / steps;
    return (kD * albedo / PI + specular) * radiance * NdotL;
}

[shader("fragment")]
float4 psMain(FragmentInput input) : SV_Target0 {
    SurfaceValues surface = graphSurface(input.fragUv, input.fragPosWorld, normalize(input.fragNormalWorld), ubo.timing.x);

    // Mask materials cut out below the cutoff before any lighting; other modes carry zero and never discard.
    if (mat.alpha.x > 0.0 && surface.opacity < mat.alpha.x) discard;

    float3 albedo = surface.albedo * input.fragColor;
    float metallic = surface.metallic;
    float roughness = clamp(surface.roughness, 0.04, 1.0);
    float3 emissive = surface.emissive;

    float3 N = normalize(input.fragNormalWorld);
    float3 V = normalize(-ubo.front.xyz);

    // F0 = 0.04 for dielectrics, baseColor for metals.
    float3 F0 = lerp(float3(0.04), albedo, metallic);

    float3 Lo = float3(0.0);

    for (int i = 0; i < uboLights; i++) {
        PointLight light = ubo.pointLights[i];
        if ((asuint(light.position.w) & input.fragLayerMask) == 0u) continue;
        float3 toLight = light.position.xyz - input.fragPosWorld;
        float distSq = dot(toLight, toLight);
        float attenuation = 1.0 / max(distSq, 1e-4);

        if (attenuation * light.color.w < 0.01) continue;

        float3 radiance = light.color.rgb * light.color.w * attenuation;
        Lo += shade(N, V, toLight * rsqrt(distSq), albedo, metallic, roughness, F0, radiance, surface.steps);
    }

    // Directional light does not attenuate: the sun reaches every surface at the same strength.
    for (int i = 0; i < uboDirectionalLights; i++) {
        DirectionalLight light = ubo.directionalLights[i];
        if ((asuint(light.direction.w) & input.fragLayerMask) == 0u) continue;
        if (light.color.w < 1e-4) continue;

        float3 L = normalize(-light.direction.xyz);
        Lo += shade(N, V, L, albedo, metallic, roughness, F0, light.color.rgb * light.color.w, surface.steps);
    }

    float3 ambient = ubo.ambientColor.rgb * ubo.ambientColor.w * albedo;
    float3 color = ambient + Lo + emissive;

    // Reinhard tonemap; the sRGB swapchain handles final encoding.
    color = color / (color + float3(1.0));
    // Only blended materials carry opacity into the target; opaque and cut-out pixels store full alpha.
    return float4(color, mat.alpha.y > 0.5 ? surface.opacity : 1.0);
}
