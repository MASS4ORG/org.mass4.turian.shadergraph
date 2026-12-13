using MASS4.StableIdentity;

namespace Turian.ShaderGraph.Tests;

/// <summary>Authors shader graphs in code through the MASS4.Graph editor commands, the way the examples are written.</summary>
internal sealed class GraphAuthor
{
    readonly GraphAsset asset = new();
    readonly GraphEditor editor;
    Node? fragment;
    Node? vertex;

    /// <summary>Starts an empty graph in the given registry.</summary>
    public GraphAuthor(GraphTypeRegistry registry)
    {
        editor = new GraphEditor(new GraphDocument(registry, asset.GraphId));
    }

    /// <summary>Adds an input variable with a default and returns the port that reads it.</summary>
    public ElementId Input(string name, StableId type, object value)
    {
        var variable = new GraphVariable(ElementId.New(), name, type, VariableScope.Input) { DefaultValue = value };
        Run(new SetVariableCommand(variable));
        return Read(variable);
    }

    /// <summary>Adds a node of the given type and returns it, so its ports can be wired.</summary>
    public Node Add(NodeType type, object? payload = null)
    {
        var command = new AddNodeCommand(type, payload);
        Run(command);
        return new Node(command);
    }

    /// <summary>Connects an output port to an input port.</summary>
    public void Connect(ElementId from, ElementId to) => Run(new ConnectCommand(from, to));

    /// <summary>
    /// Feeds a material property from the given port, through the Fragment node or, for the vertex offset, the Vertex node.
    /// The bake and the generated shader both read the property.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="name"/> is no material property of type <paramref name="type"/>.</exception>
    public void Output(string name, StableId type, ElementId from)
    {
        var slot = Slot(name, type);
        var node = slot == MaterialNodes.VertexSlot
            ? vertex ??= Add(MaterialNodes.Vertex)
            : fragment ??= Add(MaterialNodes.Fragment, MaterialNodes.DefaultPayload());
        Connect(from, node.Port(slot.Key));
    }

    /// <summary>Declares a material property the way graphs saved before material nodes did: an output variable and its sink.</summary>
    public void LegacyOutput(string name, StableId type, ElementId from)
    {
        var variable = new GraphVariable(ElementId.New(), name, type, VariableScope.Output);
        Run(new SetVariableCommand(variable));
        var sink = new AddNodeCommand(DataflowNodes.Output, new VariableReference(variable.Id));
        Run(sink);
        Connect(from, sink.PortId(DataflowNodes.ResultKey));
    }

    static MaterialSlot Slot(string name, StableId type)
    {
        var slot = MaterialNodes.SlotNamed(name) ?? throw new ArgumentException($"{name} is no material property.", nameof(name));
        return slot.Type.Id == type ? slot : throw new ArgumentException($"{name} takes another type.", nameof(type));
    }

    /// <summary>Finishes the graph, laying the nodes out and saving it to a graph asset.</summary>
    public GraphAsset Build()
    {
        Layout();
        asset.Save(editor.Document);
        return asset;
    }

    /// <summary>
    /// Places each node one column left of its nearest consumer, so the outputs sit on the right and each input sits
    /// beside the node it feeds. Columns start at zero, and nodes in a column stack down in document order.
    /// </summary>
    void Layout()
    {
        var document = editor.Document;
        var consumers = new Dictionary<ElementId, List<ElementId>>();
        foreach (var edge in document.Edges)
        {
            var source = document.GetPort(edge.Source).NodeId;
            if (!consumers.TryGetValue(source, out var targets))
            {
                consumers[source] = targets = [];
            }

            targets.Add(document.GetPort(edge.Target).NodeId);
        }

        var column = new Dictionary<ElementId, int>();
        int Column(ElementId node)
        {
            if (!column.TryGetValue(node, out var value))
            {
                value = consumers.TryGetValue(node, out var targets) ? targets.Min(target => Column(target)) - 1 : 0;
                column[node] = value;
            }

            return value;
        }

        var nodes = document.Nodes.ToList();
        if (nodes.Count == 0)
        {
            return;
        }

        var first = nodes.Min(node => Column(node.Id));
        var rows = new Dictionary<int, int>();
        foreach (var node in nodes)
        {
            var col = Column(node.Id) - first;
            var row = rows.GetValueOrDefault(col);
            rows[col] = row + 1;
            Run(new MoveNodeCommand(node.Id, new GraphPoint(col * 300, row * 240)));
        }
    }

    ElementId Read(GraphVariable variable)
    {
        var read = new AddNodeCommand(DataflowNodes.GetVariable, new VariableReference(variable.Id));
        Run(read);
        return read.PortId(DataflowNodes.ValueKey);
    }

    void Run(IGraphCommand command)
    {
        if (!editor.Execute(command).Succeeded)
        {
            throw new InvalidOperationException("A graph authoring command failed.");
        }
    }

    /// <summary>A node added to the graph, addressed by its ports' keys.</summary>
    public sealed class Node(AddNodeCommand command)
    {
        /// <summary>The port with the given key on this node.</summary>
        public ElementId Port(StableId key) => command.PortId(key);
    }

    /// <summary>Converts an RGB triple to a colour value with full alpha.</summary>
    public static Vector4 Rgb(float r, float g, float b) => new(r, g, b, 1f);
}
