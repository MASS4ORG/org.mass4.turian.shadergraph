using System.Globalization;
using System.Numerics;
using MASS4.Graph.Dataflow;

namespace Turian.Editor.ShaderGraph;

/// <summary>
/// Gives a shader graph's view its node bodies: a value row with − and + for each parameter, a row for each material
/// input the Fragment and Vertex nodes leave unwired, and a preview slot under each node that yields a colour, scalar or
/// vector. It also converts a graph saved with output variables to material nodes, and keeps the Fragment node from being
/// deleted. Other graphs keep the plain node look.
/// </summary>
public sealed class ShaderGraphViewDecorator : IGraphViewDecorator
{
    const double PreviewHeight = 72;
    const double StepperHeight = 30;
    const double SlotHeight = 28;
    const float StepSize = 0.05f;

    /// <inheritdoc />
    public void Decorate(GraphDocumentView view, GraphTypes types)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(types);
        _ = ShaderGraphAuthoring.MigrateOutputs(view.Editor.Document, command => view.Execute(command).Succeeded);
        var document = view.Editor.Document;
        if (!IsShaderGraph(document))
        {
            return;
        }

        KeepFragment(view);
        var preview = new ShaderGraphPreview(view, types);
        var pending = new Queue<Action>();
        view.ContentHeight = node => (Steppable(document, node) ? StepperHeight : 0)
            + (Previewable(node) ? PreviewHeight : 0)
            + OpenSlots(document, node).Sum(slot => Steppable(slot) ? 2 * SlotHeight : SlotHeight);
        view.NodePresenter = (gui, visual) => DrawBody(gui, view, document, preview, pending, visual);
    }

    /// <summary>Whether a graph has material nodes, or still has the output variables that convert to them.</summary>
    /// <param name="document">The graph.</param>
    public static bool IsShaderGraph(GraphDocument document) =>
        document.Nodes.Any(static node => node.TypeId == MaterialNodes.Fragment.Id || node.TypeId == MaterialNodes.Vertex.Id)
        || document.Variables.Any(static v => v.Scope == VariableScope.Output && MaterialNodes.SlotNamed(v.Name) is not null);

    /// <summary>Whether a node has a value output that its body previews.</summary>
    /// <param name="node">The node.</param>
    public static bool Previewable(GraphNode node) => node.Ports.Any(static port => port.Direction == PortDirection.Output
        && (port.TypeId == ShaderGraphNodes.Scalar.Id || port.TypeId == ShaderGraphNodes.Colour.Id
            || port.TypeId == ShaderGraphNodes.Vector2Type.Id || port.TypeId == ShaderGraphNodes.Vector3Type.Id));

    // The Fragment node carries the material, so an edit that would remove it is undone. The flag stops the undo's own
    // change from undoing again.
    static void KeepFragment(GraphDocumentView view)
    {
        var restoring = false;
        view.Editor.Document.Changed += (document, _) =>
        {
            if (restoring || document.Nodes.Any(static node => node.TypeId == MaterialNodes.Fragment.Id) || !view.Editor.CanUndo)
            {
                return;
            }

            restoring = true;
            try
            {
                view.Undo();
            }
            finally
            {
                restoring = false;
            }
        };
    }

    static bool Steppable(GraphDocument document, GraphNode node) =>
        Parameter(document, node) is { Scope: VariableScope.Input } variable
        && (variable.TypeId == ShaderGraphNodes.Scalar.Id || variable.TypeId == ShaderGraphNodes.Colour.Id);

    // A parameter node reads an input variable; its default is what the steppers change.
    static GraphVariable? Parameter(GraphDocument document, GraphNode node) =>
        node.TypeId == DataflowNodes.GetVariable.Id && node.Payload is VariableReference reference
        && document.TryGetVariable(reference.Variable, out var variable) ? variable : null;

    // The slots of a material node whose input nothing wires; a wired input shows its wire instead.
    static List<MaterialSlot> OpenSlots(GraphDocument document, GraphNode node)
    {
        List<MaterialSlot> slots = [];
        if (node.TypeId == MaterialNodes.Fragment.Id)
        {
            slots.AddRange(MaterialNodes.FragmentSlots);
        }
        else if (node.TypeId == MaterialNodes.Vertex.Id)
        {
            slots.Add(MaterialNodes.VertexSlot);
        }

        return slots.Where(slot => document.GetEdges(node.GetPort(slot.Key).Id).Count == 0).ToList();
    }

    static void DrawBody(Gui gui, GraphDocumentView view, GraphDocument document, ShaderGraphPreview preview,
        Queue<Action> pending, GraphNodeVisual visual)
    {
        if (gui.Pass == Pass.Pass1Build)
        {
            // Edits wait for the next frame, so the view is never changed while it draws its nodes.
            while (pending.TryDequeue(out var action))
            {
                action();
            }
        }

        using var column = gui.Node().Expand().Direction(Axis.Vertical).Enter();
        if (Steppable(document, visual.Node))
        {
            DrawStepper(gui, view, visual.Node, pending);
        }

        foreach (var slot in OpenSlots(document, visual.Node))
        {
            DrawSlot(gui, view, visual.Node, slot, pending);
        }

        if (Previewable(visual.Node))
        {
            using var slotNode = gui.Node().ExpandWidth().Height((float)PreviewHeight).Enter();
            if (gui.Pass == Pass.Pass2Render && preview.Image(visual.Node.Id) is { } image)
            {
                var rect = gui.CurrentNode.Rect;
                image.Draw(gui, new Rect(rect.X + 4, rect.Y + 4, rect.W - 8, rect.H - 8));
            }
        }
    }

    static void DrawStepper(Gui gui, GraphDocumentView view, GraphNode node, Queue<Action> pending)
    {
        var variable = Parameter(view.Editor.Document, node)!;
        using var row = gui.Node().ExpandWidth().Height((float)StepperHeight).Direction(Axis.Horizontal).Gap(8)
            .AlignContentY(0.5f).Enter();
        if (gui.Button("−", id: $"shadergraph/step/{node.Id}/down"))
        {
            Schedule(gui, pending, () => Step(view, variable.Id, -1));
        }

        using (gui.Node().Expand().AlignContent(0.5f, 0.5f).Enter())
        {
            gui.DrawText(FormatValue(variable));
        }

        if (gui.Button("+", id: $"shadergraph/step/{node.Id}/up"))
        {
            Schedule(gui, pending, () => Step(view, variable.Id, 1));
        }
    }

    // One unwired material input: its name and value, with − and + for the values that step.
    // A node is narrow, so a steppable input takes two lines: its name, then its value and steppers. A texture input has
    // no value to step, so its name and value share one line, which the node's edge clips rather than another control.
    static void DrawSlot(Gui gui, GraphDocumentView view, GraphNode node, MaterialSlot slot, Queue<Action> pending)
    {
        var value = Value(node, slot);
        if (!Steppable(slot))
        {
            using var line = gui.Node().ExpandWidth().Height((float)SlotHeight).AlignContentY(0.5f).Enter();
            gui.DrawText($"{slot.Label}  {FormatSlot(slot, value)}");
            return;
        }

        using (gui.Node().ExpandWidth().Height((float)SlotHeight).AlignContentY(0.5f).Enter())
        {
            gui.DrawText(slot.Label);
        }

        using var row = gui.Node().ExpandWidth().Height((float)SlotHeight).Direction(Axis.Horizontal).Gap(4)
            .AlignContentY(0.5f).Enter();
        using (gui.Node().Expand().Enter())
        {
            gui.DrawText(FormatSlot(slot, value));
        }

        if (gui.Button("−", id: $"shadergraph/slot/{node.Id}/{slot.Name}/down"))
        {
            Schedule(gui, pending, () => StepSlot(view, node.Id, slot, -1));
        }

        if (gui.Button("+", id: $"shadergraph/slot/{node.Id}/{slot.Name}/up"))
        {
            Schedule(gui, pending, () => StepSlot(view, node.Id, slot, 1));
        }
    }

    static void Schedule(Gui gui, Queue<Action> pending, Action step)
    {
        pending.Enqueue(step);
        gui.RequestFrame();
    }

    static void Step(GraphDocumentView view, ElementId variableId, float direction)
    {
        if (!view.Editor.Document.TryGetVariable(variableId, out var variable))
        {
            return;
        }

        var delta = direction * StepSize;
        var next = variable.DefaultValue switch
        {
            float scalar => (object)MathF.Round(scalar + delta, 2),
            Vector4 colour => new Vector4(Clamp(colour.X + delta), Clamp(colour.Y + delta), Clamp(colour.Z + delta),
                colour.W),
            _ => null
        };
        if (next is not null)
        {
            view.Execute(ShaderGraphAuthoring.SetDefault(variable, next));
        }
    }

    // Shading steps are whole numbers from 0 to 16. Alpha cutoff is unset until the author raises it; stepping below zero unsets it.
    static void StepSlot(GraphDocumentView view, ElementId nodeId, MaterialSlot slot, float direction)
    {
        if (!view.Editor.Document.TryGetNode(nodeId, out var node))
        {
            return;
        }

        var current = Value(node, slot);
        object? next = (current, slot.Name) switch
        {
            (null, "alphaCutoff") when direction > 0 => 0.5f,
            (float scalar, "alphaCutoff") when scalar <= 0 && direction < 0 => null,
            (float scalar, "shadingSteps") => MathF.Min(16f, MathF.Max(0f, scalar + direction)),
            (float scalar, _) => MathF.Round(Math.Clamp(scalar + direction * StepSize, 0f, 1f), 2),
            (Vector4 colour, _) => new Vector4(Clamp(colour.X + direction * StepSize), Clamp(colour.Y + direction * StepSize),
                Clamp(colour.Z + direction * StepSize), colour.W),
            _ => current,
        };
        if (!Equals(next, current))
        {
            view.Execute(ShaderGraphAuthoring.SetSlotDefault(node, slot.Name, next));
        }
    }

    static bool Steppable(MaterialSlot slot) =>
        slot.Type.Id == ShaderGraphNodes.Scalar.Id || slot.Type.Id == ShaderGraphNodes.Colour.Id;

    static object? Value(GraphNode node, MaterialSlot slot) =>
        node.Payload is IReadOnlyDictionary<string, object?> values && values.TryGetValue(slot.Name, out var value) ? value : null;

    static string FormatSlot(MaterialSlot slot, object? value) => value switch
    {
        null => "off",
        float scalar when slot.Name == "shadingSteps" => scalar.ToString("0", CultureInfo.InvariantCulture),
        float scalar => scalar.ToString("0.00", CultureInfo.InvariantCulture),
        Vector4 colour => $"#{Byte(colour.X):X2}{Byte(colour.Y):X2}{Byte(colour.Z):X2}",
        Guid texture => texture == Guid.Empty ? "none" : texture.ToString("N")[..8],
        _ => "",
    };

    static string FormatValue(GraphVariable variable) => variable.DefaultValue switch
    {
        float scalar => scalar.ToString("0.00", CultureInfo.InvariantCulture),
        Vector4 colour => $"#{Byte(colour.X):X2}{Byte(colour.Y):X2}{Byte(colour.Z):X2}",
        _ => ""
    };

    static float Clamp(float channel) => Math.Clamp(channel, 0f, 1f);

    static byte Byte(float channel) => (byte)MathF.Round(Clamp(channel) * 255f);
}
