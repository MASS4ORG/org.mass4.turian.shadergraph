using MASS4.StableIdentity;
using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.ShaderGraph.Tests;

/// <summary>Baking a material graph writes each named output to its material property.</summary>
public sealed class BakeTests
{
    static readonly Guid TextureId = new("3b2a1c0d-5e6f-4a7b-8c9d-0e1f2a3b4c5d");

    /// <summary>
    /// Albedo is tint × intensity and alpha comes from the opacity output; metallic, roughness, emissive (a mix of two
    /// colours) and the normal texture reach their material properties.
    /// </summary>
    [Fact]
    public void Bake_NamedOutputs_SetTheirMaterialProperties()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = Authored.Build(types.Registry, TextureId);

        var material = ShaderGraphMaterial.Bake(types, asset);

        Assert.Equal(new Vector4(0.5f, 0.25f, 0.125f, 0.25f), material.BaseColorFactor);
        Assert.Equal(0.9f, material.MetallicFactor);
        Assert.Equal(0.3f, material.RoughnessFactor);
        Assert.Equal(new Vector3(0.5f, 0.25f, 0f), material.EmissiveFactor);
        Assert.Equal(TextureId, material.NormalTexture?.AssetId);
        Assert.Null(material.BaseColorTexture);
    }

    /// <summary>A graph that moves vertices bakes both programs, so the vertex stage replaces the standard shader's.</summary>
    [Fact]
    public void Bake_VertexOffsetGraph_AttachesBothPrograms()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = SurfaceExamples.All["wind-sway"](types.Registry);

        var material = ShaderGraphBaker.Bake(types, asset);

        Assert.NotNull(material.SurfaceProgram?.Fragment);
        Assert.NotNull(material.SurfaceProgram?.Vertex);
    }

    /// <summary>An output that names no material property fails the bake rather than being dropped.</summary>
    [Fact]
    public void Bake_OutputNamingNoProperty_Throws()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = Authored.Build(types.Registry, TextureId, extraOutput: "tintCopy");

        Assert.Throws<InvalidOperationException>(() => ShaderGraphMaterial.Bake(types, asset));
    }

    /// <summary>An opacity below one blends the material, unless an alpha cut-out makes it a mask; an unset opacity stays opaque.</summary>
    [Fact]
    public void Bake_OpacityBelowOne_Blends_UnlessACutOutIsSet()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);

        Assert.Equal(AlphaMode.Blend, ShaderGraphMaterial.Bake(types, Authored.Build(types.Registry, TextureId)).AlphaMode);
        Assert.Equal(AlphaMode.Mask, ShaderGraphMaterial.Bake(types, SurfaceExamples.All["dissolve"](types.Registry)).AlphaMode);
        Assert.Equal(AlphaMode.Opaque,
            ShaderGraphMaterial.Bake(types, ShaderGraphAuthoring.CreateTemplate(types, ShaderGraphTemplate.Blank)).AlphaMode);
    }

    /// <summary>Builds the graph the bake tests evaluate and saves it as a graph asset.</summary>
    static class Authored
    {
        public static GraphAsset Build(GraphTypeRegistry registry, Guid texture, string? extraOutput = null)
        {
            var asset = new GraphAsset();
            var editor = new GraphEditor(new GraphDocument(registry, asset.GraphId));

            var tint = Input(editor, "tint", ShaderGraphNodes.Colour.Id, new Vector4(1f, 0.5f, 0.25f, 1f));
            var intensity = Input(editor, "intensity", ShaderGraphNodes.Scalar.Id, 0.5f);
            var opacity = Input(editor, "opacity", ShaderGraphNodes.Scalar.Id, 0.25f);
            var metallic = Input(editor, "metallic", ShaderGraphNodes.Scalar.Id, 0.9f);
            var roughness = Input(editor, "roughness", ShaderGraphNodes.Scalar.Id, 0.3f);
            var black = Input(editor, "black", ShaderGraphNodes.Colour.Id, new Vector4(0f, 0f, 0f, 1f));
            var orange = Input(editor, "orange", ShaderGraphNodes.Colour.Id, new Vector4(1f, 0.5f, 0f, 1f));
            var normal = Input(editor, "normal", ShaderGraphNodes.Texture.Id, texture);

            var scale = Node(editor, ShaderGraphNodes.Scale);
            Connect(editor, Read(editor, tint), scale.PortId(ShaderGraphNodes.AKey));
            Connect(editor, Read(editor, intensity), scale.PortId(ShaderGraphNodes.BKey));

            var mix = Node(editor, ShaderGraphNodes.Mix);
            Connect(editor, Read(editor, black), mix.PortId(ShaderGraphNodes.AKey));
            Connect(editor, Read(editor, orange), mix.PortId(ShaderGraphNodes.BKey));
            Connect(editor, Read(editor, intensity), mix.PortId(ShaderGraphNodes.FactorKey));

            Output(editor, "albedo", ShaderGraphNodes.Colour.Id, scale.PortId(ShaderGraphNodes.OutKey));
            Output(editor, "opacity", ShaderGraphNodes.Scalar.Id, Read(editor, opacity));
            Output(editor, "metallic", ShaderGraphNodes.Scalar.Id, Read(editor, metallic));
            Output(editor, "roughness", ShaderGraphNodes.Scalar.Id, Read(editor, roughness));
            Output(editor, "emissive", ShaderGraphNodes.Colour.Id, mix.PortId(ShaderGraphNodes.OutKey));
            Output(editor, "normalTexture", ShaderGraphNodes.Texture.Id, Read(editor, normal));
            if (extraOutput is not null)
            {
                Output(editor, extraOutput, ShaderGraphNodes.Colour.Id, Read(editor, tint));
            }

            asset.Save(editor.Document);
            return asset;
        }

        static GraphVariable Input(GraphEditor editor, string name, StableId type, object value)
        {
            var variable = new GraphVariable(ElementId.New(), name, type, VariableScope.Input) { DefaultValue = value };
            Run(editor, new SetVariableCommand(variable));
            return variable;
        }

        static void Output(GraphEditor editor, string name, StableId type, ElementId source)
        {
            var variable = new GraphVariable(ElementId.New(), name, type, VariableScope.Output);
            Run(editor, new SetVariableCommand(variable));
            var sink = new AddNodeCommand(DataflowNodes.Output, new VariableReference(variable.Id));
            Run(editor, sink);
            Connect(editor, source, sink.PortId(DataflowNodes.ResultKey));
        }

        static AddNodeCommand Node(GraphEditor editor, NodeType type)
        {
            var node = new AddNodeCommand(type);
            Run(editor, node);
            return node;
        }

        static ElementId Read(GraphEditor editor, GraphVariable variable)
        {
            var read = new AddNodeCommand(DataflowNodes.GetVariable, new VariableReference(variable.Id));
            Run(editor, read);
            return read.PortId(DataflowNodes.ValueKey);
        }

        static void Connect(GraphEditor editor, ElementId source, ElementId target) =>
            Run(editor, new ConnectCommand(source, target));

        static void Run(GraphEditor editor, IGraphCommand command) =>
            Assert.True(editor.Execute(command).Succeeded);
    }
}
