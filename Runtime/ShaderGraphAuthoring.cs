using System.Collections.Generic;
using System.Linq;
using Turian.Engine.Graph;

namespace Turian.Engine.ShaderGraph;

/// <summary>
/// The edits a shader graph author makes on the blackboard and the Fragment and Vertex nodes: inputs, defaults and
/// removals. The material nodes' inputs are named after the material properties they set, so the bake can read them back.
/// </summary>
public static class ShaderGraphAuthoring
{
    /// <summary>
    /// The commands that declare a property with a default, and place a node that reads it. The name is the kind and a
    /// number, such as <c>color1</c>, unique within the graph.
    /// </summary>
    /// <param name="document">The graph the property goes into.</param>
    /// <param name="type">The colour, scalar, three-component vector or texture type of the property.</param>
    /// <param name="name">The name's stem, such as <c>color</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="type"/> is none of those types.</exception>
    public static IReadOnlyList<IGraphCommand> AddInput(GraphDocument document, StableId type, string name)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        object value = type == ShaderGraphNodes.Colour.Id ? Vector4.One
            : type == ShaderGraphNodes.Scalar.Id ? 0f
            : type == ShaderGraphNodes.Vector3Type.Id ? Vector3.Zero
            : type == ShaderGraphNodes.Texture.Id ? Guid.Empty
            : throw new ArgumentException("A property is a colour, scalar, vector or texture.", nameof(type));
        var number = 1;
        while (document.Variables.Any(v => v.Scope == VariableScope.Input && v.Name == $"{name}{number}"))
        {
            number++;
        }

        var variable = new GraphVariable(ElementId.New(), $"{name}{number}", type, VariableScope.Input) { DefaultValue = value };
        return [new SetVariableCommand(variable), new AddNodeCommand(DataflowNodes.GetVariable, new VariableReference(variable.Id))];
    }

    /// <summary>The command that sets an input's default. The id is kept, so the nodes that read the input stay wired.</summary>
    /// <param name="variable">The input as it is now.</param>
    /// <param name="value">The new default, a <see cref="Vector4"/> for a colour or a float for a scalar.</param>
    public static IGraphCommand SetDefault(GraphVariable variable, object value)
    {
        ArgumentNullException.ThrowIfNull(variable);
        return new SetVariableCommand(new GraphVariable(variable.Id, variable.Name, variable.TypeId, variable.Scope) { DefaultValue = value });
    }

    /// <summary>The command that sets a material property's value on a Fragment or Vertex node, or unsets it when null.</summary>
    /// <param name="node">The material node.</param>
    /// <param name="name">The material property, such as <c>albedo</c>.</param>
    /// <param name="value">The new value, or null to leave the property unset.</param>
    public static IGraphCommand SetSlotDefault(GraphNode node, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(node);
        return new SetPayloadCommand(node.Id, MaterialNodes.With(node.Payload, name, value));
    }

    /// <summary>The command that removes a blackboard variable.</summary>
    /// <param name="variable">The variable's id.</param>
    public static IGraphCommand Remove(ElementId variable) => new RemoveVariableCommand(variable);

    /// <summary>
    /// Converts a graph saved with output variables to material nodes. Each output becomes the input of the Fragment or
    /// Vertex node with its name, keeps the source it was wired to, and takes its value as the default. Each command goes
    /// through <paramref name="execute"/>, so the editor records it and undo reverts it.
    /// </summary>
    /// <param name="document">The graph as it is now.</param>
    /// <param name="execute">Runs one command on the graph and reports whether it succeeded.</param>
    /// <returns>False when the graph has no legacy output, or when a command failed partway.</returns>
    public static bool MigrateOutputs(GraphDocument document, Func<IGraphCommand, bool> execute)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(execute);
        var wires = document.Variables
            .Where(static v => v.Scope == VariableScope.Output && MaterialNodes.SlotNamed(v.Name) is not null)
            .Select(output => Wire(document, output))
            .ToList();
        if (wires.Count == 0)
        {
            return false;
        }

        var fragment = document.Nodes.FirstOrDefault(static n => n.TypeId == MaterialNodes.Fragment.Id);
        var vertex = document.Nodes.FirstOrDefault(static n => n.TypeId == MaterialNodes.Vertex.Id);
        var ports = new Dictionary<StableId, ElementId>();
        var fragmentWires = wires.Where(w => MaterialNodes.FragmentSlots.Contains(w.Slot)).ToList();
        var vertexWires = wires.Where(w => w.Slot == MaterialNodes.VertexSlot).ToList();
        if (!Place(fragment, MaterialNodes.Fragment, MaterialNodes.DefaultPayload(), fragmentWires, execute, ports) ||
            !Place(vertex, MaterialNodes.Vertex, new Dictionary<string, object?>(), vertexWires, execute, ports))
        {
            return false;
        }

        foreach (var wire in wires.Where(static w => w.Feed is not null))
        {
            if (!execute(new ConnectCommand(wire.Feed!.Value, ports[wire.Slot.Key])))
            {
                return false;
            }
        }

        foreach (var wire in wires)
        {
            if ((wire.Sink is { } sink && !execute(new RemoveNodeCommand(sink))) || !execute(new RemoveVariableCommand(wire.Output.Id)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// A new graph from a template: a Fragment node with its defaults, and for Lit and Decal the inputs wired to it. Lit
    /// feeds a colour and a roughness to the surface. Decal tints the albedo, and its opacity fades with the distance
    /// from the decal's centre plane, as the decal example does.
    /// </summary>
    /// <param name="types">The graph types the graph is authored in.</param>
    /// <param name="template">The template to start from.</param>
    public static GraphAsset CreateTemplate(GraphTypes types, ShaderGraphTemplate template)
    {
        ArgumentNullException.ThrowIfNull(types);
        var asset = new GraphAsset();
        var editor = new GraphEditor(new GraphDocument(types.Registry, asset.GraphId));
        var fragment = new AddNodeCommand(MaterialNodes.Fragment, MaterialNodes.DefaultPayload(), ElementId.New());
        Run(editor, fragment);
        Run(editor, new MoveNodeCommand(fragment.NodeId, new GraphPoint(320, 0)));
        switch (template)
        {
            case ShaderGraphTemplate.Lit:
                Connect(editor, Input(editor, "color", ShaderGraphNodes.Colour.Id, Vector4.One, new GraphPoint(0, 0)),
                    fragment, "albedo");
                Connect(editor, Input(editor, "roughness", ShaderGraphNodes.Scalar.Id, 0.5f, new GraphPoint(0, 120)),
                    fragment, "roughness");
                break;
            case ShaderGraphTemplate.Decal:
                Connect(editor, Input(editor, "tint", ShaderGraphNodes.Colour.Id, new Vector4(1f, 0.2f, 0.1f, 1f),
                    new GraphPoint(0, 0)), fragment, "albedo");
                Connect(editor, DecalOpacity(editor), fragment, "opacity");
                break;
            case ShaderGraphTemplate.Blank:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(template), template, null);
        }

        asset.Save(editor.Document);
        return asset;
    }

    /// <summary>The commands that place a starter graph: a colour input, <c>color</c>, wired to the Fragment node's base colour.</summary>
    /// <param name="types">The graph types the graph is authored in.</param>
    public static GraphAsset CreateStarter(GraphTypes types) => CreateTemplate(types, ShaderGraphTemplate.Lit);

    // The opacity of a decal: the distance of its surface point from the centre plane, plus half, so it fades out.
    static ElementId DecalOpacity(GraphEditor editor)
    {
        var local = Node(editor, SurfaceNodes.DecalLocal, new GraphPoint(0, 120));
        var split = Node(editor, SurfaceNodes.Split3, new GraphPoint(160, 120));
        Connect(editor, local.PortId(ShaderGraphNodes.OutKey), split.PortId(ShaderGraphNodes.AKey));
        var abs = Node(editor, SurfaceNodes.Abs, new GraphPoint(320, 120));
        Connect(editor, split.PortId(ShaderGraphNodes.ZKey), abs.PortId(ShaderGraphNodes.AKey));
        var half = Input(editor, "half", ShaderGraphNodes.Scalar.Id, 0.5f, new GraphPoint(320, 240));
        var sum = Node(editor, SurfaceNodes.Add, new GraphPoint(480, 120));
        Connect(editor, abs.PortId(ShaderGraphNodes.OutKey), sum.PortId(ShaderGraphNodes.AKey));
        Connect(editor, half, sum.PortId(ShaderGraphNodes.BKey));
        return sum.PortId(ShaderGraphNodes.OutKey);
    }

    // Declares a property with a value and places a node that reads it at a point of the canvas.
    static ElementId Input(GraphEditor editor, string name, StableId type, object value, GraphPoint at)
    {
        var variable = new GraphVariable(ElementId.New(), name, type, VariableScope.Input) { DefaultValue = value };
        Run(editor, new SetVariableCommand(variable));
        var read = new AddNodeCommand(DataflowNodes.GetVariable, new VariableReference(variable.Id));
        Run(editor, read);
        Run(editor, new MoveNodeCommand(read.NodeId, at));
        return read.PortId(DataflowNodes.ValueKey);
    }

    // Places a surface node at a point of the canvas.
    static AddNodeCommand Node(GraphEditor editor, ShaderNode node, GraphPoint at)
    {
        var add = new AddNodeCommand(node.Type, nodeId: ElementId.New());
        Run(editor, add);
        Run(editor, new MoveNodeCommand(add.NodeId, at));
        return add;
    }

    static void Connect(GraphEditor editor, ElementId from, AddNodeCommand to, string slot) =>
        Run(editor, new ConnectCommand(from, to.PortId(MaterialNodes.SlotNamed(slot)!.Key)));

    static void Connect(GraphEditor editor, ElementId from, ElementId to) => Run(editor, new ConnectCommand(from, to));

    // Reads one legacy output and the source its sink was wired to, before any command changes the graph.
    static LegacyWire Wire(GraphDocument document, GraphVariable output)
    {
        var sink = document.Nodes.FirstOrDefault(n => n.TypeId == DataflowNodes.Output.Id
            && n.Payload is VariableReference reference && reference.Variable == output.Id);
        var feed = sink is null ? null : document.Edges.FirstOrDefault(e => e.Target == sink.Ports[0].Id);
        return new(output, sink?.Id, feed?.Source, MaterialNodes.SlotNamed(output.Name)!);
    }

    // Writes the wired properties into the node, creating it when the graph has none, and records its ports by key.
    static bool Place(
        GraphNode? node,
        NodeType type,
        IReadOnlyDictionary<string, object?> start,
        IReadOnlyList<LegacyWire> wires,
        Func<IGraphCommand, bool> execute,
        Dictionary<StableId, ElementId> ports)
    {
        if (wires.Count == 0)
        {
            return true;
        }

        var payload = node?.Payload as IReadOnlyDictionary<string, object?> ?? start;
        foreach (var wire in wires)
        {
            payload = MaterialNodes.With(payload, wire.Slot.Name, wire.Output.DefaultValue ?? MaterialNodes.Zero(wire.Slot.Type.Id));
        }

        if (node is null)
        {
            var add = new AddNodeCommand(type, payload, ElementId.New());
            if (!execute(add))
            {
                return false;
            }

            foreach (var declaration in type.Ports)
            {
                ports[declaration.Key] = add.PortId(declaration.Key);
            }

            return true;
        }

        if (!execute(new SetPayloadCommand(node.Id, payload)))
        {
            return false;
        }

        foreach (var port in node.Ports)
        {
            ports[port.Declaration.Key] = port.Id;
        }

        return true;
    }

    static void Run(GraphEditor editor, IGraphCommand command)
    {
        if (!editor.Execute(command).Succeeded)
        {
            throw new InvalidOperationException("The starter graph could not be authored.");
        }
    }

    /// <summary>A legacy output, the sink that defined it and the source that fed the sink.</summary>
    sealed record LegacyWire(GraphVariable Output, ElementId? Sink, ElementId? Feed, MaterialSlot Slot);
}
