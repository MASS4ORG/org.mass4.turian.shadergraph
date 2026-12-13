using System.Numerics;
using Gaya.Sdk;

namespace Turian.Editor.ShaderGraph;

/// <summary>
/// The Properties blackboard of an open shader graph: each property with its value and a remove button, and a + menu that
/// adds a colour, float, range, texture or vector. It reads the document through the workspace each frame, like the canvas
/// does.
/// </summary>
/// <param name="workspace">The open tabs.</param>
/// <param name="documentId">The id of the panel's document.</param>
public sealed class ShaderGraphBlackboardPanel(AssetWorkspace workspace, string documentId) : IPanel
{
    /// <summary>The panel's id in the dock layout.</summary>
    public const string PanelId = "turian.shadergraph.blackboard";

    bool addOpen;
    Vector2 addAt;

    /// <inheritdoc />
    public void Render(Gui gui)
    {
        ArgumentNullException.ThrowIfNull(gui);
        var document = workspace.Find(documentId)?.Document as GraphWorkspaceDocument;
        if (document is not { IsDisposed: false, View: { } view })
        {
            return;
        }

        using var panel = gui.Node().Expand().Direction(Axis.Vertical).Gap(6).Padding(6).Enter();
        if (document.IsReadOnly)
        {
            gui.DrawText("This graph is read-only.");
        }
        else
        {
            DrawHeader(gui, view);
        }

        foreach (var variable in view.Editor.Document.Variables.OrderBy(static v => v.Scope).ThenBy(static v => v.Name))
        {
            using (gui.Node().ExpandWidth().Direction(Axis.Vertical).Gap(2).Enter())
            {
                gui.DrawText(variable.Scope == VariableScope.Input ? $"{variable.Name}  {TypeName(variable.TypeId)}"
                    : $"{variable.Name}  (output)");
                using var row = gui.Node().ExpandWidth().Direction(Axis.Horizontal).Gap(6).AlignContentY(0.5f).Enter();
                if (!document.IsReadOnly && variable.Scope == VariableScope.Input)
                {
                    EditDefault(gui, view, variable);
                }

                if (!document.IsReadOnly && gui.Button("Remove", id: $"shadergraph/remove/{variable.Id}"))
                {
                    view.Execute(ShaderGraphAuthoring.Remove(variable.Id));
                }
            }
        }
    }

    // The heading and the + button; the menu opens under the button.
    void DrawHeader(Gui gui, GraphDocumentView view)
    {
        using (gui.Node().ExpandWidth().Direction(Axis.Horizontal).Gap(6).AlignContentY(0.5f).Enter())
        {
            gui.DrawText("Properties");
            using (gui.Node().Expand().Enter())
            {
            }

            if (gui.Pass == Pass.Pass2Render)
            {
                var rect = gui.CurrentNode.Rect;
                addAt = new Vector2(rect.X + rect.W - 120, rect.Y + rect.H);
            }

            if (gui.Button("+ Add", id: "shadergraph/properties/add"))
            {
                addOpen = !addOpen;
            }
        }

        gui.CascadeMenu(ref addOpen, addAt, menu => BuildAddMenu(menu, view));
    }

    static void BuildAddMenu(FlyoutBuilder menu, GraphDocumentView view)
    {
        menu.Item("Color", () => Execute(view, ShaderGraphAuthoring.AddInput(view.Editor.Document, ShaderGraphNodes.Colour.Id, "color")))
            .Item("Float", () => Execute(view, ShaderGraphAuthoring.AddInput(view.Editor.Document, ShaderGraphNodes.Scalar.Id, "float")))
            // A range is a float today: a property has no field for its limits, so both use the same 0 to 1 slider.
            .Item("Range", () => Execute(view, ShaderGraphAuthoring.AddInput(view.Editor.Document, ShaderGraphNodes.Scalar.Id, "range")))
            .Item("Texture", () => Execute(view, ShaderGraphAuthoring.AddInput(view.Editor.Document, ShaderGraphNodes.Texture.Id, "texture")))
            .Item("Vector", () => Execute(view, ShaderGraphAuthoring.AddInput(view.Editor.Document, ShaderGraphNodes.Vector3Type.Id, "vector")));
    }

    // The default is edited in place: a colour picker, sliders for a float or a vector. A texture has no picker yet.
    static void EditDefault(Gui gui, GraphDocumentView view, GraphVariable variable)
    {
        var id = $"shadergraph/default/{variable.Id}";
        if (variable.TypeId == ShaderGraphNodes.Colour.Id)
        {
            var value = variable.DefaultValue is Vector4 rgba ? rgba : Vector4.One;
            var color = Guinevere.Color.FromArgb(ToByte(value.W), ToByte(value.X), ToByte(value.Y), ToByte(value.Z));
            if (gui.ColorField(ref color, ColorPickerOptions.For(gui) with { Alpha = true }, id: id).Changed)
            {
                view.Execute(ShaderGraphAuthoring.SetDefault(variable, new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f)));
            }
        }
        else if (variable.TypeId == ShaderGraphNodes.Scalar.Id)
        {
            // shortcut: the slider covers 0 to 1 only, so a larger default needs a number field, upgrade when a graph needs one.
            var value = variable.DefaultValue is float scalar ? scalar : 0f;
            if (gui.Slider(ref value, 0f, 1f, 0f, showValue: true, id: id).Changed)
            {
                view.Execute(ShaderGraphAuthoring.SetDefault(variable, value));
            }
        }
        else if (variable.TypeId == ShaderGraphNodes.Vector3Type.Id)
        {
            // shortcut: each component slides from -1 to 1, a larger range needs a number field, upgrade when a graph needs one.
            var value = variable.DefaultValue is Vector3 vector ? vector : Vector3.Zero;
            var x = value.X;
            var y = value.Y;
            var z = value.Z;
            var changed = gui.Slider(ref x, -1f, 1f, 0f, showValue: true, id: $"{id}/x").Changed
                | gui.Slider(ref y, -1f, 1f, 0f, showValue: true, id: $"{id}/y").Changed
                | gui.Slider(ref z, -1f, 1f, 0f, showValue: true, id: $"{id}/z").Changed;
            if (changed)
            {
                view.Execute(ShaderGraphAuthoring.SetDefault(variable, new Vector3(x, y, z)));
            }
        }
        else if (variable.TypeId == ShaderGraphNodes.Texture.Id)
        {
            // shortcut: a texture property takes no value from the blackboard yet, so it shows that none is set.
            gui.DrawText("No texture set");
        }
    }

    static byte ToByte(float channel) => (byte)Math.Round(Math.Clamp(channel, 0f, 1f) * 255f);

    static void Execute(GraphDocumentView view, IReadOnlyList<IGraphCommand> commands)
    {
        foreach (var command in commands)
        {
            view.Execute(command);
        }
    }

    static string TypeName(StableId type) => type == ShaderGraphNodes.Colour.Id ? "color"
        : type == ShaderGraphNodes.Scalar.Id ? "float"
        : type == ShaderGraphNodes.Vector3Type.Id ? "vector"
        : type == ShaderGraphNodes.Texture.Id ? "texture"
        : type.ToString();
}
