namespace Turian.ShaderGraph.Tests;

/// <summary>
/// The fragment-stage nodes, the generated surface and the differential check: every example must give the same surface
/// values through the interpreter and through the generated shader running on the device.
/// </summary>
public sealed class SurfaceTests
{
    const float Tolerance = 1e-4f;
    const int SampleCount = 192;

    /// <summary>Every example name, one theory case each.</summary>
    public static TheoryData<string> Examples => new(SurfaceExamples.All.Keys);

    /// <summary>The Hermite ramp clamps outside its edges and rises from 0 to 1 between them.</summary>
    [Fact]
    public void Hermite_ClampsOutsideItsEdges()
    {
        Assert.Equal(0f, SurfaceNodes.Hermite(0f, 1f, -1f));
        Assert.Equal(1f, SurfaceNodes.Hermite(0f, 1f, 2f));
        Assert.Equal(0.5f, SurfaceNodes.Hermite(0f, 1f, 0.5f));
    }

    /// <summary>Equal edges give a finite result instead of propagating NaN into the surface.</summary>
    [Fact]
    public void Hermite_EqualEdges_StaysFinite()
    {
        Assert.True(float.IsFinite(SurfaceNodes.Hermite(1f, 1f, 1f)));
        Assert.True(float.IsFinite(SurfaceNodes.Hermite(1f, 1f, 0.5f)));
    }

    /// <summary>Value noise repeats for the same point and stays in [0, 1).</summary>
    [Fact]
    public void ValueNoise_IsDeterministicAndStaysInUnitRange()
    {
        foreach (var sample in SurfaceSupport.Samples(256, seed: 11))
        {
            var first = SurfaceNodes.ValueNoise(sample.Position);
            Assert.Equal(first, SurfaceNodes.ValueNoise(sample.Position));
            Assert.InRange(first, 0f, 1f);
        }
    }

    /// <summary>A surface that reads only the sample needs the fragment stage and nothing else.</summary>
    [Fact]
    public void Generate_ToonNeedsOnlyTheFragmentStage()
    {
        var generated = GenerateExample("toon");

        Assert.Equal(ShaderStages.Fragment, generated.Stages);
    }

    /// <summary>An output that names no surface value fails generation, as it fails the bake.</summary>
    [Fact]
    public void Generate_UnknownOutput_Throws()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var author = new GraphAuthor(types.Registry);
        var tint = author.Input("tint", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(1f, 0f, 0f));
        author.LegacyOutput("tintCopy", ShaderGraphNodes.Colour.Id, tint);
        var asset = author.Build();
        var document = types.Instances(asset, out _)!.Document;

        _ = Assert.Throws<NotSupportedException>(() => FragmentShaderGenerator.Generate(document));
    }

    /// <summary>A texture output binds a material slot, so the generated surface leaves it out.</summary>
    [Fact]
    public void Generate_TextureOutput_StaysOutOfTheShader()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var author = new GraphAuthor(types.Registry);
        var albedo = author.Input("albedo", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.5f, 0.5f, 0.5f));
        var texture = author.Input("normal", ShaderGraphNodes.Texture.Id, Guid.NewGuid());
        author.Output("albedo", ShaderGraphNodes.Colour.Id, albedo);
        author.Output("normalTexture", ShaderGraphNodes.Texture.Id, texture);
        var asset = author.Build();
        var document = types.Instances(asset, out _)!.Document;

        var generated = FragmentShaderGenerator.Generate(document);

        Assert.DoesNotContain("normalTexture", generated.Source, StringComparison.Ordinal);
    }

    /// <summary>Every example's fragment shader compiles with the pinned Slang compiler.</summary>
    [Theory]
    [MemberData(nameof(Examples))]
    public void Fragment_CompilesAsSlang(string name)
    {
        var source = FragmentShaderSource.Compose(GenerateExample(name));

        Assert.NotEmpty(SurfaceSupport.Compile(source, "psMain", "fragment"));
        Assert.NotEmpty(SurfaceSupport.Compile(source, "depthPsMain", "fragment"));
    }

    /// <summary>
    /// The differential check: the interpreter and the generated surface give the same six values at every sample, on the
    /// device. Skipped on a machine without a Vulkan driver.
    /// </summary>
    [Theory]
    [MemberData(nameof(Examples))]
    public void Generated_MatchesInterpreter_OnTheDevice(string name)
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All[name](types.Registry);
        var document = types.Instances(asset, out _)!.Document;
        var generated = FragmentShaderGenerator.Generate(document);
        var samples = SurfaceSupport.Samples(SampleCount, seed: 7);

        var expected = SurfaceSupport.Interpret(types, asset, samples);
        var actual = RunOnDevice(generated, samples);

        Assert.Contains(actual, v => v.Albedo.LengthSquared() > 0f);
        Assert.Empty(Compare(expected, actual).Take(10));
    }

    /// <summary>The vertex stage of a graph that moves vertices compiles with the pinned Slang compiler.</summary>
    [Fact]
    public void Vertex_CompilesAsSlang()
    {
        var source = VertexShaderSource.Compose(GenerateOffset("wind-sway"));

        Assert.NotEmpty(SurfaceSupport.Compile(source, "vsMain", "vertex"));
    }

    /// <summary>
    /// The vertex offset differential: the interpreter and the generated offset give the same displacement at every
    /// sample, on the device. The time input is part of the samples, so the sine is checked at varying times.
    /// </summary>
    [Fact]
    public void Offset_MatchesInterpreter_OnTheDevice()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["wind-sway"](types.Registry);
        var offset = VertexShaderGenerator.Generate(types.Instances(asset, out _)!.Document)!;
        var samples = SurfaceSupport.Samples(SampleCount, seed: 7);

        var expected = SurfaceSupport.InterpretOffsets(types, asset, samples);
        var spirv = SurfaceSupport.Compile(
            SurfaceSupport.OffsetProbeSource(offset), SurfaceSupport.ProbeEntryPoint, "compute");
        using var probe = OpenProbe();
        var actual = probe.RunOffsets(spirv, samples);

        Assert.Contains(actual, v => v.LengthSquared() > 0f);
        var mismatches = Enumerable.Range(0, samples.Count)
            .Where(i => Vector3.Distance(expected[i], actual[i]) > Tolerance)
            .Take(5)
            .Select(i => $"sample {i}: interpreter {expected[i]} device {actual[i]}")
            .ToList();
        Assert.Empty(mismatches);
    }

    /// <summary>The comparison is not vacuous: a shader of one graph does not match the interpreter of another.</summary>
    [Fact]
    public void Probe_DetectsADifferentGraph()
    {
        var samples = SurfaceSupport.Samples(SampleCount, seed: 7);
        var toon = GenerateExample("toon");
        var dissolve = SurfaceExamples.All["dissolve"];
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var expected = SurfaceSupport.Interpret(types, dissolve(types.Registry), samples);

        var actual = RunOnDevice(toon, samples);

        Assert.NotEmpty(Compare(expected, actual));
    }

    static GeneratedOffset GenerateOffset(string name)
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All[name](types.Registry);
        return VertexShaderGenerator.Generate(types.Instances(asset, out _)!.Document)
            ?? throw new InvalidOperationException($"{name} moves no vertices.");
    }

    static SurfaceValues[] RunOnDevice(GeneratedSurface generated, IReadOnlyList<SurfaceSample> samples)
    {
        var spirv = SurfaceSupport.Compile(
            SurfaceSupport.ProbeSource(generated), SurfaceSupport.ProbeEntryPoint, "compute");
        using var probe = OpenProbe();
        return probe.Run(spirv, samples);
    }

    static List<string> Compare(SurfaceValues[] expected, SurfaceValues[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        var mismatches = new List<string>();
        for (var i = 0; i < expected.Length; i++)
        {
            var want = Flatten(expected[i]);
            var got = Flatten(actual[i]);
            for (var field = 0; field < want.Length; field++)
            {
                if (!(Math.Abs(want[field] - got[field]) <= Tolerance))
                {
                    mismatches.Add($"sample {i} {FieldNames[field]}: interpreter {want[field]}, shader {got[field]}");
                }
            }
        }

        return mismatches;
    }

    static readonly string[] FieldNames =
        ["albedo.r", "albedo.g", "albedo.b", "opacity", "metallic", "roughness", "emissive.r", "emissive.g", "emissive.b", "steps"];

    static float[] Flatten(SurfaceValues v) =>
    [
        v.Albedo.X, v.Albedo.Y, v.Albedo.Z, v.Opacity, v.Metallic, v.Roughness, v.Emissive.X, v.Emissive.Y, v.Emissive.Z,
        v.Steps,
    ];

    static SurfaceProbe OpenProbe()
    {
        try
        {
            return new SurfaceProbe();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            Assert.Skip($"no usable Vulkan device: {ex.Message}");
            throw;
        }
    }

    static GeneratedSurface GenerateExample(string name)
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All[name](types.Registry);
        return FragmentShaderGenerator.Generate(types.Instances(asset, out _)!.Document);
    }
}
