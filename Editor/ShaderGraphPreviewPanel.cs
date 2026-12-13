using Gaya.Sdk;

namespace Turian.Editor.ShaderGraph;

/// <summary>
/// The preview of an open shader graph: the baked material on a sphere, what each material output shades to, and the
/// Slang the graph generates for its surface. It reads the document through the workspace each frame, like the blackboard
/// does; the sphere changes only when the graph is saved and bakes.
/// </summary>
/// <param name="workspace">The open tabs.</param>
/// <param name="documentId">The id of the panel's document.</param>
/// <param name="services">The studio's services, which render the sphere.</param>
public sealed class ShaderGraphPreviewPanel(AssetWorkspace workspace, string documentId, IServiceProvider services)
    : IPanel, IDisposable
{
    /// <summary>The panel's id in the dock layout.</summary>
    public const string PanelId = "turian.shadergraph.preview";

    readonly ShaderGraphSpherePreview sphere = new(services);

    /// <inheritdoc />
    public void Render(Gui gui)
    {
        ArgumentNullException.ThrowIfNull(gui);
        var document = workspace.Find(documentId)?.Document as GraphWorkspaceDocument;
        if (document is not { IsDisposed: false, View: { } view } || ShaderGraphPreview.Of(view) is not { } preview)
        {
            return;
        }

        using var panel = gui.Node().Expand().Direction(Axis.Vertical).Gap(6).Padding(6).Enter();
        DrawSphere(gui, document.SourcePath);
        // A material property shows when the graph sets it; a texture or an unset property has no colour to show.
        foreach (var slot in MaterialNodes.FragmentSlots.Append(MaterialNodes.VertexSlot))
        {
            if (preview.Material(slot.Name) is not { } image)
            {
                continue;
            }

            gui.DrawText(slot.Label);
            using (gui.Node().ExpandWidth().Height(200).Enter())
            {
                if (gui.Pass == Pass.Pass2Render)
                {
                    image.Draw(gui, gui.CurrentNode.Rect);
                }
            }
        }

        gui.DrawText("Generated Slang");
        foreach (var line in preview.Slang.Split('\n'))
        {
            gui.DrawText(line.Length == 0 ? " " : line);
        }
    }

    /// <inheritdoc />
    public void Dispose() => sphere.Dispose();

    // The baked material on a sphere; a graph that is not saved and baked yet has none to show.
    void DrawSphere(Gui gui, string? graphPath)
    {
        gui.DrawText("Baked material");
        using var node = gui.Node().ExpandWidth().Height(200).Enter();
        if (gui.Pass != Pass.Pass2Render)
        {
            return;
        }

        // The sphere is rendered here, in the draw pass only, so a frame renders it at most once.
        if (sphere.Image(graphPath) is { } image)
        {
            // The render is square; a wider box would stretch it into an ellipse, so it is centred in a square.
            var box = gui.CurrentNode.Rect;
            var side = MathF.Min(box.W, box.H);
            gui.DrawImage(image, new Rect(box.X + (box.W - side) / 2, box.Y + (box.H - side) / 2, side, side));
        }
        else
        {
            gui.DrawText("Save the graph to bake it.");
        }
    }
}
