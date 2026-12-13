using System.Collections.Generic;
using System.Linq;

namespace Turian.Engine.ShaderGraph;

/// <summary>
/// Lowers a graph's Fragment and Vertex nodes into the material output variables the interpreter compiles. Each property a
/// node input sets becomes an output whose default is the node's value and which the wired source feeds. A graph with no
/// material node is returned unchanged, so a graph saved with output variables still compiles.
/// </summary>
static class MaterialLowering
{
    /// <summary>Returns the document with its material nodes replaced by output variables, or the document itself.</summary>
    /// <param name="document">The authored document, which is not changed.</param>
    /// <exception cref="InvalidOperationException">A lowered command was rejected; the authored graph is inconsistent.</exception>
    public static GraphDocument Lower(GraphDocument document)
    {
        var fragment = document.Nodes.FirstOrDefault(static node => node.TypeId == MaterialNodes.Fragment.Id);
        var vertex = document.Nodes.FirstOrDefault(static node => node.TypeId == MaterialNodes.Vertex.Id);
        if (fragment is null && vertex is null)
        {
            return document;
        }

        var owned = new List<(GraphNode Node, MaterialSlot Slot)>();
        if (fragment is not null)
        {
            foreach (var slot in MaterialNodes.FragmentSlots)
            {
                owned.Add((fragment, slot));
            }
        }

        if (vertex is not null)
        {
            owned.Add((vertex, MaterialNodes.VertexSlot));
        }

        var replaced = owned.Select(static entry => entry.Node.Id).ToHashSet();
        var names = owned.Select(static entry => entry.Slot.Name).ToHashSet();
        var variables = document.Variables
            .Where(variable => variable.Scope == VariableScope.Output && names.Contains(variable.Name))
            .Select(static variable => variable.Id)
            .ToHashSet();
        var sinks = document.Nodes
            .Where(node => node.TypeId == DataflowNodes.Output.Id && node.Payload is VariableReference reference
                && variables.Contains(reference.Variable))
            .Select(static node => node.Id)
            .ToHashSet();

        var editor = new GraphEditor(new GraphDocument(document.Registry, document.AssetId));
        var ports = new Dictionary<ElementId, ElementId>();
        foreach (var variable in document.Variables.Where(variable => !variables.Contains(variable.Id)))
        {
            Run(editor, new SetVariableCommand(variable));
        }

        foreach (var node in document.Nodes.Where(node => !replaced.Contains(node.Id) && !sinks.Contains(node.Id)))
        {
            // An unknown node type is left for the interpreter to report.
            if (!document.TryGetNodeType(node, out var type))
            {
                return document;
            }

            var add = new AddNodeCommand(type, node.Payload, node.Id);
            Run(editor, add);
            foreach (var port in node.Ports)
            {
                ports[port.Id] = add.PortId(port.Declaration.Key);
            }
        }

        foreach (var edge in document.Edges)
        {
            if (ports.TryGetValue(edge.Source, out var source) && ports.TryGetValue(edge.Target, out var target))
            {
                Run(editor, new ConnectCommand(source, target));
            }
        }

        foreach (var (node, slot) in owned)
        {
            var port = node.GetPort(slot.Key);
            var feed = document.Edges.FirstOrDefault(edge => edge.Target == port.Id);
            var value = node.Payload is IReadOnlyDictionary<string, object?> values && values.TryGetValue(slot.Name, out var set)
                ? set
                : null;
            if (feed is null && value is null)
            {
                continue;
            }

            var variable = new GraphVariable(ElementId.New(), slot.Name, slot.Type.Id, VariableScope.Output)
            {
                DefaultValue = value,
            };
            Run(editor, new SetVariableCommand(variable));
            var sink = new AddNodeCommand(DataflowNodes.Output, new VariableReference(variable.Id));
            Run(editor, sink);
            if (feed is not null)
            {
                Run(editor, new ConnectCommand(ports[feed.Source], sink.PortId(DataflowNodes.ResultKey)));
            }
        }

        return editor.Document;
    }

    static void Run(GraphEditor editor, IGraphCommand command)
    {
        if (!editor.Execute(command).Succeeded)
        {
            throw new InvalidOperationException("The material nodes could not be lowered.");
        }
    }
}
