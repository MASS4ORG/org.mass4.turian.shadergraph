// Declarations every generated shader shares: the global UBO and instance layout the standard shaders use, the fragment
// input the vertex stage writes, the values a graph surface computes, and the integer-hash value noise. The generated
// graphSurface and graphOffset functions follow this text.

static const int uboLights = 10;
static const int uboDirectionalLights = 4;
static const float PI = 3.14159265359;

struct PointLight {
    float4 position;
    float4 color;
};

struct DirectionalLight {
    float4 direction; // xyz = direction the light travels, normalized
    float4 color;     // rgb = color, w = intensity; zero intensity disables the slot
};

struct GlobalUbo {
    column_major float4x4 projection;
    column_major float4x4 view;
    float4 front;
    float4 ambientColor;
    PointLight pointLights[uboLights];
    DirectionalLight directionalLights[uboDirectionalLights];
    float4 timing; // x = seconds the renderer has run
};

struct InstanceData {
    column_major float4x4 model;
    column_major float4x4 normal; // normal[3][3] carries the render layer's mask bits
    float4 color;
    float4 custom;
};

struct FragmentInput {
    [[vk::location(0)]] float3 fragColor;
    [[vk::location(1)]] float3 fragPosWorld;
    [[vk::location(2)]] float3 fragNormalWorld;
    [[vk::location(3)]] float2 fragUv;
    [[vk::location(4)]] float3 fragTangentWorld;
    [[vk::location(5)]] float3 fragBitangentWorld;
    [[vk::location(6)]] nointerpolation float4 fragInstanceColor;
    [[vk::location(7)]] nointerpolation float4 fragCustomData;
    [[vk::location(8)]] nointerpolation uint fragLayerMask;
};

struct SurfaceValues {
    float3 albedo;
    float opacity;
    float metallic;
    float roughness;
    float3 emissive;
    float steps; // 0 = physically shaded diffuse; n > 0 = diffuse quantized to n bands
};

// Must match valueNoise3's CPU counterpart exactly: integer arithmetic only, so both paths agree bit for bit.
uint noiseHash(int x, int y, int z) {
    uint h = asuint(x) * 374761393u + asuint(y) * 668265263u + asuint(z) * 1274126177u;
    h = (h ^ (h >> 13u)) * 1274126177u;
    h ^= h >> 16u;
    return h;
}

float latticeValue(int x, int y, int z) {
    return float(noiseHash(x, y, z) & 0xFFFFFFu) / 16777216.0;
}

float valueNoise3(float3 p) {
    float3 f = floor(p);
    int3 i = int3(f);
    float3 t = p - f;
    float3 u = t * t * (3.0 - 2.0 * t);
    float x00 = lerp(latticeValue(i.x, i.y, i.z), latticeValue(i.x + 1, i.y, i.z), u.x);
    float x10 = lerp(latticeValue(i.x, i.y + 1, i.z), latticeValue(i.x + 1, i.y + 1, i.z), u.x);
    float x01 = lerp(latticeValue(i.x, i.y, i.z + 1), latticeValue(i.x + 1, i.y, i.z + 1), u.x);
    float x11 = lerp(latticeValue(i.x, i.y + 1, i.z + 1), latticeValue(i.x + 1, i.y + 1, i.z + 1), u.x);
    return lerp(lerp(x00, x10, u.y), lerp(x01, x11, u.y), u.z);
}
