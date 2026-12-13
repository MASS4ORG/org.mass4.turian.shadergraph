using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.ShaderGraph.Tests;

/// <summary>A graph that reads the decal position is a decal: it generates a decal function and bakes a decal program.</summary>
public sealed class DecalTests
{
    /// <summary>The decal stage is declared, and the generated function is the decal's, not the surface's.</summary>
    [Fact]
    public void Generate_DecalGraph_DeclaresTheDecalStage()
    {
        var generated = GenerateDecal("decal-tint");

        Assert.True(generated.IsDecal);
        Assert.False(generated.ReadsSurface);
        Assert.Contains("SurfaceValues graphDecal(float sceneDepth, float3 decalLocal, float time)", generated.Source);
        Assert.DoesNotContain("graphSurface(", generated.Source);
    }

    /// <summary>Both decal stages of the composed module compile with the pinned Slang compiler.</summary>
    [Fact]
    public void Decal_CompilesAsSlangForBothStages()
    {
        var source = DecalShaderSource.Compose(GenerateDecal("decal-tint"));

        Assert.NotEmpty(SurfaceSupport.Compile(source, "decalVsMain", "vertex"));
        Assert.NotEmpty(SurfaceSupport.Compile(source, "decalPsMain", "fragment"));
    }

    /// <summary>A decal cannot read the surface point: the box is drawn without one, so the graph is refused.</summary>
    [Fact]
    public void Generate_DecalReadingTheSurface_Throws()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var a = new GraphAuthor(types.Registry);
        var uv = a.Add(SurfaceNodes.SurfaceUv.Type).Port(ShaderGraphNodes.OutKey);
        var uvSplit = a.Add(SurfaceNodes.Split2.Type);
        a.Connect(uv, uvSplit.Port(ShaderGraphNodes.AKey));
        var local = a.Add(SurfaceNodes.Split3.Type);
        a.Connect(a.Add(SurfaceNodes.DecalLocal.Type).Port(ShaderGraphNodes.OutKey), local.Port(ShaderGraphNodes.AKey));
        var sum = a.Add(SurfaceNodes.Add.Type);
        a.Connect(uvSplit.Port(ShaderGraphNodes.XKey), sum.Port(ShaderGraphNodes.AKey));
        a.Connect(local.Port(ShaderGraphNodes.ZKey), sum.Port(ShaderGraphNodes.BKey));
        a.Output("albedo", ShaderGraphNodes.Colour.Id, a.Input("tint", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(1f, 1f, 1f)));
        a.Output("opacity", ShaderGraphNodes.Scalar.Id, sum.Port(ShaderGraphNodes.OutKey));
        var document = types.Instances(a.Build(), out _)!.Document;

        Assert.Throws<NotSupportedException>(() => FragmentShaderGenerator.Generate(document));
    }

    /// <summary>Baking a decal graph attaches only the decal program: the standard shader and surface stay as they are.</summary>
    [Fact]
    public void Bake_DecalGraph_AttachesOnlyTheDecalProgram()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var material = ShaderGraphBaker.Bake(types, SurfaceExamples.Decals["decal-tint"](types.Registry));

        Assert.NotNull(material.DecalProgram?.Vertex);
        Assert.NotNull(material.DecalProgram?.Fragment);
        Assert.Null(material.SurfaceProgram);
    }

    /// <summary>The Decal template bakes as a decal, the same as the decal example it mirrors.</summary>
    [Fact]
    public void Bake_DecalTemplate_AttachesTheDecalProgram()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var material = ShaderGraphBaker.Bake(types, ShaderGraphAuthoring.CreateTemplate(types, ShaderGraphTemplate.Decal));

        Assert.NotNull(material.DecalProgram?.Fragment);
        Assert.Null(material.SurfaceProgram);
    }

    static GeneratedSurface GenerateDecal(string name)
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var document = types.Instances(SurfaceExamples.Decals[name](types.Registry), out _)!.Document;
        return FragmentShaderGenerator.Generate(document);
    }
}
