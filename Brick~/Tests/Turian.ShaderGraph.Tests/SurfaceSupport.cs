using Slangc.NET;

namespace Turian.ShaderGraph.Tests;

/// <summary>The six surface values a graph computes at one point, as the interpreter and the probe both return them.</summary>
internal sealed record SurfaceValues(
    Vector3 Albedo,
    float Opacity,
    float Metallic,
    float Roughness,
    Vector3 Emissive,
    float Steps);

/// <summary>Shared test plumbing: the interpreter path, the device probe's source, sample points and the Slang compiler.</summary>
internal static class SurfaceSupport
{
    /// <summary>Slang entry point of the probe, defined in <see cref="ProbeEntry"/>.</summary>
    public const string ProbeEntryPoint = "csProbe";

    const string OffsetProbeEntry = """
        [[vk::binding(0, 0)]] StructuredBuffer<float4> probeInputs;
        [[vk::binding(1, 0)]] RWStructuredBuffer<float4> probeOutputs;

        [shader("compute")]
        [numthreads(64, 1, 1)]
        void csProbe(uint3 id : SV_DispatchThreadID) {
            uint at = id.x * 3;
            float4 uv = probeInputs[at];
            float4 position = probeInputs[at + 1];
            float4 normal = probeInputs[at + 2];
            probeOutputs[at] = float4(graphOffset(uv.xy, position.xyz, normal.xyz, uv.z), 0.0);
        }
        """;

    const string ProbeEntry = """
        [[vk::binding(0, 0)]] StructuredBuffer<float4> probeInputs;
        [[vk::binding(1, 0)]] RWStructuredBuffer<float4> probeOutputs;

        [shader("compute")]
        [numthreads(64, 1, 1)]
        void csProbe(uint3 id : SV_DispatchThreadID) {
            uint at = id.x * 3;
            float4 uv = probeInputs[at];
            float4 position = probeInputs[at + 1];
            float4 normal = probeInputs[at + 2];
            SurfaceValues s = graphSurface(uv.xy, position.xyz, normal.xyz, uv.z);
            probeOutputs[at] = float4(s.albedo, s.opacity);
            probeOutputs[at + 1] = float4(s.metallic, s.roughness, s.steps, 0.0);
            probeOutputs[at + 2] = float4(s.emissive, 0.0);
        }
        """;

    /// <summary>Evaluates the graph in the interpreter at each sample, one fresh instance per point.</summary>
    /// <exception cref="InvalidOperationException">The graph does not compile.</exception>
    public static SurfaceValues[] Interpret(GraphTypes types, GraphAsset asset, IReadOnlyList<SurfaceSample> samples)
    {
        var instances = types.Instances(asset, out _)
            ?? throw new InvalidOperationException("The graph does not compile.");
        var values = new SurfaceValues[samples.Count];
        for (var i = 0; i < samples.Count; i++)
        {
            instances.Context.Set(samples[i]);
            var instance = instances.Start();
            try
            {
                instances.Evaluate(instance, 0);
                values[i] = Read(instances, instance);
            }
            finally
            {
                instances.Stop(instance);
            }
        }

        return values;
    }

    /// <summary>The Slang of a probe: the shared declarations, the generated surface and the compute entry point.</summary>
    public static string ProbeSource(GeneratedSurface surface) =>
        FragmentShaderSource.Common() + "\n" + surface.Source + "\n" + ProbeEntry + "\n";

    /// <summary>The Slang of an offset probe: the shared declarations, the generated offset and a compute entry point that writes it.</summary>
    public static string OffsetProbeSource(GeneratedOffset offset) =>
        FragmentShaderSource.Common() + "\n" + offset.Source + "\n" + OffsetProbeEntry + "\n";

    /// <summary>Evaluates the graph's vertex offset in the interpreter at each sample.</summary>
    /// <exception cref="InvalidOperationException">The graph does not compile or has no vertex offset.</exception>
    public static Vector3[] InterpretOffsets(GraphTypes types, GraphAsset asset, IReadOnlyList<SurfaceSample> samples)
    {
        var instances = types.Instances(asset, out _)
            ?? throw new InvalidOperationException("The graph does not compile.");
        var output = instances.Document.Variables.FirstOrDefault(v =>
                v.Scope == VariableScope.Output && v.Name == VertexShaderGenerator.OffsetOutput)
            ?? throw new InvalidOperationException("The graph has no vertex offset.");
        var values = new Vector3[samples.Count];
        for (var i = 0; i < samples.Count; i++)
        {
            instances.Context.Set(samples[i]);
            var instance = instances.Start();
            try
            {
                instances.Evaluate(instance, 0);
                values[i] = instances.Graph.ReadOutput<Vector3>(instances.Context, instances.Buffer, instance, output.Id);
            }
            finally
            {
                instances.Stop(instance);
            }
        }

        return values;
    }

    /// <summary>Compiles Slang source with the pinned compiler into SPIR-V for the given entry point.</summary>
    /// <exception cref="InvalidOperationException">The compiler rejects the source.</exception>
    public static byte[] Compile(string source, string entry, string stage)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, $"slang-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "generated.slang");
        try
        {
            File.WriteAllText(file, source);
            return SlangCompiler.Compile(
            [
                file, "-target", "spirv", "-profile", "spirv_1_5", "-entry", entry, "-stage", stage,
            ]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Deterministic sample points: texture coordinates, positions across [-3, 3) and unit normals.</summary>
    public static IReadOnlyList<SurfaceSample> Samples(int count, int seed)
    {
        var random = new Random(seed);
        var samples = new List<SurfaceSample>(count);
        for (var i = 0; i < count; i++)
        {
            var uv = new Vector2(random.NextSingle(), random.NextSingle());
            var position = new Vector3(
                (random.NextSingle() * 6f) - 3f, (random.NextSingle() * 6f) - 3f, (random.NextSingle() * 6f) - 3f);
            var normal = Vector3.Normalize(new Vector3(
                random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) + new Vector3(0f, 0.001f, 0f));
            var time = random.NextSingle() * 10f;
            samples.Add(new SurfaceSample(uv, position, normal, time));
        }

        return samples;
    }

    static SurfaceValues Read(GraphInstances instances, InstanceHandle instance)
    {
        var values = new Dictionary<string, object>();
        foreach (var output in instances.Document.Variables.Where(static v => v.Scope == VariableScope.Output))
        {
            if (output.TypeId == ShaderGraphNodes.Colour.Id)
            {
                values[output.Name] = instances.Graph.ReadOutput<Vector4>(instances.Context, instances.Buffer, instance, output.Id);
            }
            else if (output.TypeId == ShaderGraphNodes.Scalar.Id)
            {
                values[output.Name] = instances.Graph.ReadOutput<float>(instances.Context, instances.Buffer, instance, output.Id);
            }
        }

        return new SurfaceValues(
            Colour(values, "albedo"),
            Scalar(values, "opacity", 1f),
            Scalar(values, "metallic", 0f),
            Scalar(values, "roughness", 0f),
            Colour(values, "emissive"),
            Scalar(values, "shadingSteps", 0f));
    }

    static Vector3 Colour(Dictionary<string, object> values, string name)
    {
        if (!values.TryGetValue(name, out var value))
        {
            return Vector3.Zero;
        }

        var colour = (Vector4)value;
        return new Vector3(colour.X, colour.Y, colour.Z);
    }

    static float Scalar(Dictionary<string, object> values, string name, float fallback) =>
        values.TryGetValue(name, out var value) ? (float)value : fallback;
}
