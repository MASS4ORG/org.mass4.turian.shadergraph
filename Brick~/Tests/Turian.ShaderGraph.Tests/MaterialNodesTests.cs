namespace Turian.ShaderGraph.Tests;

/// <summary>Material nodes lower to the outputs the bake reads, and graphs saved with output variables convert to them.</summary>
public sealed class MaterialNodesTests
{
    /// <summary>A graph saved with output variables converts to the Fragment node, keeping each output's wire and value.</summary>
    [Fact]
    public void MigrateOutputs_MovesEachOutputOntoTheFragmentNode_KeepingItsWire()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = Author(types, legacy: true);
        var document = asset.Load(types.Registry).Document!;
        var editor = new GraphEditor(document);

        Assert.True(ShaderGraphAuthoring.MigrateOutputs(document, command => editor.Execute(command).Succeeded));

        Assert.DoesNotContain(document.Variables, static v => v.Scope == VariableScope.Output);
        var fragment = Assert.Single(document.Nodes, static node => node.TypeId == MaterialNodes.Fragment.Id);
        Assert.Single(document.GetEdges(fragment.GetPort(MaterialNodes.SlotNamed("albedo")!.Key).Id));
        Assert.Single(document.GetEdges(fragment.GetPort(MaterialNodes.SlotNamed("roughness")!.Key).Id));
    }

    /// <summary>A converted graph and the graph it came from interpret to the same surface values.</summary>
    [Fact]
    public void LegacyOutputs_InterpretToTheSameValuesAsMaterialNodes()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var legacy = Author(types, legacy: true);
        var modern = Author(types, legacy: false);
        var samples = SurfaceSupport.Samples(8, 3);

        Assert.Equal(SurfaceSupport.Interpret(types, legacy, samples), SurfaceSupport.Interpret(types, modern, samples));
    }

    /// <summary>A graph with no material node reaches the interpreter unchanged.</summary>
    [Fact]
    public void Lower_LeavesAGraphWithoutMaterialNodesAsItIs()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = new GraphAuthor(types.Registry).Build();
        var document = asset.Load(types.Registry).Document!;

        Assert.Same(document, types.Lower(document));
    }

    /// <summary>Unwired material properties keep their defaults: an opaque white albedo, rough and not metallic.</summary>
    [Fact]
    public void Bake_UnwiredPropertiesTakeTheFragmentDefaults()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = ShaderGraphAuthoring.CreateTemplate(types, ShaderGraphTemplate.Blank);

        var material = ShaderGraphMaterial.Bake(types, asset);

        Assert.Equal(1f, material.RoughnessFactor);
        Assert.Equal(0f, material.MetallicFactor);
        Assert.NotEqual(AlphaMode.Mask, material.AlphaMode);
    }

    /// <summary>An alpha cutoff masks the material only when a value reaches it.</summary>
    [Fact]
    public void AlphaCutoff_MasksTheMaterialOnlyWhenWired()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var author = new GraphAuthor(types.Registry);
        var gloss = author.Input("gloss", ShaderGraphNodes.Scalar.Id, 0.3f);
        author.Output("alphaCutoff", ShaderGraphNodes.Scalar.Id, gloss);

        var material = ShaderGraphMaterial.Bake(types, author.Build());

        Assert.Equal(AlphaMode.Mask, material.AlphaMode);
        Assert.Equal(0.3f, material.AlphaCutoff);
        Assert.NotEqual(AlphaMode.Mask, ShaderGraphMaterial.Bake(types, ShaderGraphAuthoring.CreateStarter(types)).AlphaMode);
    }

    // A graph whose albedo is tint and whose roughness is gloss, declared as legacy outputs or as material nodes.
    static GraphAsset Author(GraphTypes types, bool legacy)
    {
        var author = new GraphAuthor(types.Registry);
        var tint = author.Input("tint", ShaderGraphNodes.Colour.Id, Vector4.One);
        var gloss = author.Input("gloss", ShaderGraphNodes.Scalar.Id, 0.3f);
        if (legacy)
        {
            author.LegacyOutput("albedo", ShaderGraphNodes.Colour.Id, tint);
            author.LegacyOutput("roughness", ShaderGraphNodes.Scalar.Id, gloss);
        }
        else
        {
            author.Output("albedo", ShaderGraphNodes.Colour.Id, tint);
            author.Output("roughness", ShaderGraphNodes.Scalar.Id, gloss);
        }

        return author.Build();
    }
}
