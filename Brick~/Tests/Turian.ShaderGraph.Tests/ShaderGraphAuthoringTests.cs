namespace Turian.ShaderGraph.Tests;

/// <summary>The blackboard's edits declare inputs with defaults, and the Fragment node takes the material values.</summary>
public sealed class ShaderGraphAuthoringTests
{
    /// <summary>An input gets a default of its type and a fresh name each time.</summary>
    [Fact]
    public void AddInput_NamesEachInputFreshAndDefaultsItsValue()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var asset = new GraphAsset();
        var editor = new GraphEditor(new GraphDocument(types.Registry, asset.GraphId));

        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Colour.Id, "color"));
        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Scalar.Id, "float"));
        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Scalar.Id, "float"));

        var inputs = editor.Document.Variables.Where(static v => v.Scope == VariableScope.Input).ToList();
        Assert.Equal(["color1", "float1", "float2"], inputs.Select(static v => v.Name));
        Assert.Equal(Vector4.One, inputs[0].DefaultValue);
        Assert.Equal(0f, inputs[1].DefaultValue);
    }

    /// <summary>A vector and a texture input start at zero and at no texture; other types are refused.</summary>
    [Fact]
    public void AddInput_DefaultsVectorAndTextureAndRefusesOtherTypes()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var editor = new GraphEditor(new GraphDocument(types.Registry, new GraphAsset().GraphId));

        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Vector3Type.Id, "vector"));
        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Texture.Id, "texture"));

        var inputs = editor.Document.Variables.ToList();
        Assert.Equal(Vector3.Zero, inputs[0].DefaultValue);
        Assert.Equal(Guid.Empty, inputs[1].DefaultValue);
        Assert.Throws<ArgumentException>(() => ShaderGraphAuthoring.AddInput(editor.Document, MaterialNodes.Fragment.Id, "x"));
    }

    /// <summary>Setting an input's default keeps its id and name, so the node that reads it stays wired.</summary>
    [Fact]
    public void SetDefault_ChangesTheValueAndKeepsTheInputWired()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var editor = new GraphEditor(new GraphDocument(types.Registry, new GraphAsset().GraphId));
        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Scalar.Id, "float"));
        var input = editor.Document.Variables.Single();

        Assert.True(editor.Execute(ShaderGraphAuthoring.SetDefault(input, 0.5f)).Succeeded);

        var edited = Assert.Single(editor.Document.Variables);
        Assert.Equal(input.Id, edited.Id);
        Assert.Equal(input.Name, edited.Name);
        Assert.Equal(0.5f, edited.DefaultValue);
    }

    /// <summary>Removing an input takes its variable away.</summary>
    [Fact]
    public void Remove_TakesTheInputVariableAway()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var editor = new GraphEditor(new GraphDocument(types.Registry, new GraphAsset().GraphId));
        Execute(editor, ShaderGraphAuthoring.AddInput(editor.Document, ShaderGraphNodes.Colour.Id, "color"));
        var variable = editor.Document.Variables.Single();

        Assert.True(editor.Execute(ShaderGraphAuthoring.Remove(variable.Id)).Succeeded);

        Assert.Empty(editor.Document.Variables);
    }

    /// <summary>A starter graph resolves every node once the shader nodes are in the registry the editor uses.</summary>
    [Fact]
    public void CreateStarter_ResolvesEveryNode_WhenShaderNodesAreRegistered()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var document = ShaderGraphAuthoring.CreateStarter(types).Load(types.Registry).Document;

        Assert.NotNull(document);
        Assert.NotEmpty(document.Nodes);
        Assert.All(document.Nodes, node => Assert.True(document.TryGetNodeType(node, out _)));
    }

    /// <summary>The starter has a Fragment node that the tint feeds, and no output variable.</summary>
    [Fact]
    public void CreateStarter_WiresTintIntoTheFragmentNode()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var document = ShaderGraphAuthoring.CreateStarter(types).Load(types.Registry).Document!;

        var fragment = Assert.Single(document.Nodes, static node => node.TypeId == MaterialNodes.Fragment.Id);
        var albedo = fragment.GetPort(MaterialNodes.SlotNamed("albedo")!.Key);
        Assert.Single(document.GetEdges(albedo.Id));
        Assert.DoesNotContain(document.Variables, static v => v.Scope == VariableScope.Output);
    }

    /// <summary>Each template wires the Fragment node's ports it promises: Lit a colour and roughness, Decal a tint and opacity, Blank none.</summary>
    [Theory]
    [InlineData(ShaderGraphTemplate.Lit, new[] { "albedo", "roughness" })]
    [InlineData(ShaderGraphTemplate.Decal, new[] { "albedo", "opacity" })]
    [InlineData(ShaderGraphTemplate.Blank, new string[0])]
    public void CreateTemplate_WiresTheFragmentPortsItPromises(ShaderGraphTemplate template, string[] wired)
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var document = ShaderGraphAuthoring.CreateTemplate(types, template).Load(types.Registry).Document!;

        var fragment = Assert.Single(document.Nodes, static node => node.TypeId == MaterialNodes.Fragment.Id);
        var connected = MaterialNodes.FragmentSlots
            .Where(slot => document.GetEdges(fragment.GetPort(slot.Key).Id).Count > 0)
            .Select(static slot => slot.Name);
        Assert.Equal(wired.OrderBy(static name => name), connected.OrderBy(static name => name));
    }

    /// <summary>Setting a material property's value changes the node's payload, and unsetting it removes the value.</summary>
    [Fact]
    public void SetSlotDefault_SetsAndUnsetsTheMaterialValue()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);
        var document = ShaderGraphAuthoring.CreateStarter(types).Load(types.Registry).Document!;
        var editor = new GraphEditor(document);
        var fragment = document.Nodes.Single(static node => node.TypeId == MaterialNodes.Fragment.Id);

        Assert.True(editor.Execute(ShaderGraphAuthoring.SetSlotDefault(fragment, "roughness", 0.25f)).Succeeded);
        Assert.Equal(0.25f, ((IReadOnlyDictionary<string, object?>)fragment.Payload!)["roughness"]);

        Assert.True(editor.Execute(ShaderGraphAuthoring.SetSlotDefault(fragment, "roughness", null)).Succeeded);
        Assert.False(((IReadOnlyDictionary<string, object?>)fragment.Payload!).ContainsKey("roughness"));
    }

    static void Execute(GraphEditor editor, IReadOnlyList<IGraphCommand> commands)
    {
        foreach (var command in commands)
        {
            Assert.True(editor.Execute(command).Succeeded);
        }
    }
}
