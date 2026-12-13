namespace Turian.ShaderGraph.Tests;

/// <summary>Material graphs map their declared albedo output to the PBR material factors.</summary>
public sealed class MaterialMappingTests
{
    /// <summary>
    /// The graph computes albedo = tint × intensity; the material's base colour factor takes the albedo's RGB and
    /// alpha 1, whatever alpha the graph produced.
    /// </summary>
    [Fact]
    public void Albedo_TintTimesIntensity_MapsToBaseColorFactorRgbWithAlphaOne()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var (asset, tint, intensity, albedo) = MaterialGraph.CreateTintedAlbedo(types.Registry);

        var instances = types.Instances(asset, out var diagnostics);
        Assert.NotNull(instances);
        Assert.Empty(diagnostics);
        var instance = instances.Start();
        instances.Graph.SetVariable(instances.Buffer, instance, tint, new Vector4(0.5f, 1f, 0.25f, 0.5f));
        instances.Graph.SetVariable(instances.Buffer, instance, intensity, 0.5f);
        instances.Evaluate(instance, 0);
        var material = new MaterialAsset();

        ShaderGraphMaterial.ApplyAlbedo(material, instances.Graph.ReadOutput<Vector4>(
            instances.Context, instances.Buffer, instance, albedo));

        Assert.Equal(new Vector4(0.25f, 0.5f, 0.125f, 1f), material.BaseColorFactor);
    }

    /// <summary>An alphaCutoff output selects the Mask alpha mode and its threshold, so the graph sets its own alpha mode.</summary>
    [Fact]
    public void AlphaCutoffOutput_SelectsTheMaskAlphaMode()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["dissolve"](types.Registry);

        var material = ShaderGraphMaterial.Bake(types, asset);

        Assert.Equal(AlphaMode.Mask, material.AlphaMode);
        Assert.Equal(0.5f, material.AlphaCutoff);
    }

    /// <summary>A graph without an alphaCutoff output keeps the opaque alpha mode.</summary>
    [Fact]
    public void WithoutAlphaCutoffOutput_StaysOpaque()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["toon"](types.Registry);

        var material = ShaderGraphMaterial.Bake(types, asset);

        Assert.Equal(AlphaMode.Opaque, material.AlphaMode);
    }

    /// <summary>Saves a material graph with exposed tint and intensity and a declared albedo output.</summary>
    static class MaterialGraph
    {
        public static (GraphAsset Asset, ElementId Tint, ElementId Intensity, ElementId Albedo) CreateTintedAlbedo(
            GraphTypeRegistry registry)
        {
            var asset = new GraphAsset();
            var editor = new GraphEditor(new GraphDocument(registry, asset.GraphId));
            var tint = new GraphVariable(ElementId.New(), "tint", ShaderGraphNodes.Colour.Id, VariableScope.Input)
            {
                DefaultValue = new Vector4(1f, 0.5f, 0.25f, 1f),
            };
            var intensity = new GraphVariable(ElementId.New(), "intensity", ShaderGraphNodes.Scalar.Id, VariableScope.Input)
            {
                DefaultValue = 2f,
            };
            var albedo = new GraphVariable(ElementId.New(), "albedo", ShaderGraphNodes.Colour.Id, VariableScope.Output)
            {
                DefaultValue = new Vector4(0f, 0f, 0f, 1f),
            };
            var tintRead = new AddNodeCommand(DataflowNodes.GetVariable, new VariableReference(tint.Id));
            var intensityRead = new AddNodeCommand(DataflowNodes.GetVariable, new VariableReference(intensity.Id));
            var scale = new AddNodeCommand(ShaderGraphNodes.Scale);
            var output = new AddNodeCommand(DataflowNodes.Output, new VariableReference(albedo.Id));
            var built = editor.Execute(new CompositeCommand("Tinted albedo",
            [
                new SetVariableCommand(tint), new SetVariableCommand(intensity), new SetVariableCommand(albedo),
                tintRead, intensityRead, scale, output,
                new ConnectCommand(tintRead.PortId(DataflowNodes.ValueKey), scale.PortId(ShaderGraphNodes.AKey)),
                new ConnectCommand(intensityRead.PortId(DataflowNodes.ValueKey), scale.PortId(ShaderGraphNodes.BKey)),
                new ConnectCommand(scale.PortId(ShaderGraphNodes.OutKey), output.PortId(DataflowNodes.ResultKey)),
            ]));
            Assert.True(built.Succeeded);
            asset.Save(editor.Document);
            return (asset, tint.Id, intensity.Id, albedo.Id);
        }
    }
}
