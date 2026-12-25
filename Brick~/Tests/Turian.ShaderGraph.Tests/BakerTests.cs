using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.ShaderGraph.Tests;

/// <summary>Baking a graph writes its compiled fragment program into the material, and the program survives serialization.</summary>
public sealed class BakerTests
{
    /// <summary>A baked toon material carries a SPIR-V fragment program with the same bytes after a save and load.</summary>
    [Fact]
    public void Bake_WritesFragmentProgram_ThatSurvivesSerialization()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["toon"](types.Registry);

        var material = ShaderGraphBaker.Bake(types, asset);
        var loaded = Serializer.LoadData<MaterialAsset>(Serializer.Serialize(material));

        Assert.NotNull(material.SurfaceProgram);
        Assert.Equal(material.SurfaceProgram.Fragment, loaded?.SurfaceProgram?.Fragment);
        Assert.NotEmpty(material.SurfaceProgram.Depth!);
        Assert.Equal(material.SurfaceProgram.Depth, loaded?.SurfaceProgram?.Depth);
    }

    /// <summary>The baked properties stay what the factor bake sets; the program is added beside them.</summary>
    [Fact]
    public void Bake_KeepsMaterialProperties_AndAddsTheProgram()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["dissolve"](types.Registry);

        var material = ShaderGraphBaker.Bake(types, asset);

        Assert.Equal(ShaderGraphMaterial.Bake(types, asset).RoughnessFactor, material.RoughnessFactor);
        Assert.NotEmpty(material.SurfaceProgram!.Fragment);
    }

    /// <summary>A graph that never reads the surface bakes no program, so the standard shader keeps its textures.</summary>
    [Fact]
    public void Bake_FactorGraph_KeepsTheStandardShader()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var author = new GraphAuthor(types.Registry);
        var roughness = author.Input("roughness", ShaderGraphNodes.Scalar.Id, 0.5f);
        author.Output("roughness", ShaderGraphNodes.Scalar.Id, roughness);

        var material = ShaderGraphBaker.Bake(types, author.Build());

        Assert.Null(material.SurfaceProgram);
        Assert.Equal(0.5f, material.RoughnessFactor);
    }

    /// <summary>The lava surface reads time through noise, so its generated Slang moves and is not a constant colour.</summary>
    [Fact]
    public void Lava_BakesSlangThatReadsTimeThroughNoise()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["animated-lava"](types.Registry);

        var material = ShaderGraphBaker.Bake(types, asset);
        var source = FragmentShaderGenerator.Generate(asset.Load(types.Registry).Document!).Source;

        Assert.NotNull(material.SurfaceProgram);
        Assert.Contains("= time;", source);
        Assert.Contains("= valueNoise3(", source);
        Assert.True(source.Split('\n').Length > 12, "The lava source is too short to be the whole surface.");
    }
}
