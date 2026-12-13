using System.Numerics;
using System.Runtime.CompilerServices;
using MASS4.Graph.State;

namespace Turian.Editor.ShaderGraph;

/// <summary>A small image drawn as cells inside a node's content slot, with row-major packed <c>0xRRGGBBAA</c> colours.</summary>
/// <param name="Width">Cells per row.</param>
/// <param name="Height">Rows.</param>
/// <param name="Pixels">Row-major packed colours.</param>
public sealed record NodePreview(int Width, int Height, uint[] Pixels)
{
    /// <summary>Packs unit-range channels, clamping out-of-range values.</summary>
    public static uint Pack(float r, float g, float b, float a = 1) =>
        (Byte(r) << 24) | (Byte(g) << 16) | (Byte(b) << 8) | Byte(a);

    /// <summary>Draws the cells centred in a rectangle, keeping their aspect ratio.</summary>
    /// <param name="gui">The frame's interface.</param>
    /// <param name="rect">The area to fill.</param>
    public void Draw(Gui gui, Rect rect)
    {
        var cell = MathF.Min(rect.W / Width, rect.H / Height);
        var originX = rect.X + (rect.W - cell * Width) / 2;
        var originY = rect.Y + (rect.H - cell * Height) / 2;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var left = originX + x * cell;
                var top = originY + y * cell;
                // Overlapping by half a unit hides seams between anti-aliased cells.
                gui.DrawRectFilled(left, top, left + cell + 0.5f, top + cell + 0.5f,
                    Guinevere.Color.FromRgba(Pixels[y * Width + x]));
            }
        }
    }

    static uint Byte(float value) => (uint)MathF.Round(Math.Clamp(float.IsNaN(value) ? 0 : value, 0, 1) * 255);
}

/// <summary>
/// The per-pixel previews of a shader graph's node outputs. Each document change compiles the graph and shades a grid of
/// surface points on the UI thread, which a graph of this size does well within a frame.
/// </summary>
// shortcut: previews shade on the UI thread at every change, move to a background renderer when graphs grow past a few dozen nodes
public sealed class ShaderGraphPreview
{
    /// <summary>Surface points per preview side; each point is one shaded sample.</summary>
    public const int Size = 12;

    static readonly ConditionalWeakTable<GraphDocumentView, ShaderGraphPreview> previews = new();

    readonly GraphDocumentView view;
    readonly GraphTypes types;
    readonly Dictionary<ElementId, NodePreview> images = [];
    readonly Dictionary<string, NodePreview> materials = [];

    /// <summary>Previews the view's graph and keeps them current as it changes.</summary>
    /// <param name="view">The view of the shader graph.</param>
    /// <param name="types">The graph types the document compiles against.</param>
    public ShaderGraphPreview(GraphDocumentView view, GraphTypes types)
    {
        this.view = view;
        this.types = types;
        previews.AddOrUpdate(view, this);
        view.Editor.Document.Changed += OnChanged;
        Refresh();
    }

    /// <summary>The Slang the graph generates for its surface, or the reason it cannot.</summary>
    public string Slang { get; private set; } = "";

    /// <summary>The preview of the graph shown in a view, or null when the view is not a shader graph.</summary>
    /// <param name="view">The view.</param>
    public static ShaderGraphPreview? Of(GraphDocumentView view) =>
        previews.TryGetValue(view, out var preview) ? preview : null;

    /// <summary>The image of a node's output, or the image of an output node's value; null when there is none yet.</summary>
    /// <param name="node">The node.</param>
    public NodePreview? Image(ElementId node) => images.GetValueOrDefault(node);

    /// <summary>The image of a material property the Fragment or Vertex node sets, by its name; null when there is none yet.</summary>
    /// <param name="name">The material property, such as <c>albedo</c>.</param>
    public NodePreview? Material(string name) => materials.GetValueOrDefault(name);

    void OnChanged(GraphDocument document, IReadOnlyList<GraphChange> changes)
    {
        if (changes.Any(static change => change.Kind is not (GraphChangeKind.LayoutChanged or GraphChangeKind.GroupAdded
            or GraphChangeKind.GroupRemoved or GraphChangeKind.GroupChanged)))
        {
            Refresh();
        }
    }

    void Refresh()
    {
        images.Clear();
        materials.Clear();
        var document = view.Editor.Document;
        // The material nodes are lowered to outputs first, so the compiled graph and the generated Slang both see them.
        var lowered = types.Lower(document);
        Slang = Generate(lowered);
        if (types.Interpreter.Compile(lowered).Graph is not { } graph)
        {
            return;
        }

        // Node observations come keyed by a node's output port, so the port maps to its node. The node ids are kept by
        // lowering, so the view's nodes match.
        var ports = new Dictionary<ElementId, ElementId>();
        foreach (var node in lowered.Nodes.Where(ShaderGraphViewDecorator.Previewable))
        {
            ports[node.Ports.First(static port => port.Direction == PortDirection.Output).Id] = node.Id;
        }

        var pixels = new Dictionary<ElementId, uint[]>();
        var named = new Dictionary<string, uint[]>();
        var context = new EvaluationContext().Set(new StateTime());
        var buffer = new InstanceBuffer(graph.InstanceLayout);
        var observations = new List<GraphObservation>();
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var uv = new Vector2((x + 0.5f) / Size, (y + 0.5f) / Size);
                context.Set(new SurfaceSample(uv, new Vector3(uv.X, uv.Y, 0), Vector3.UnitZ));
                var instance = buffer.Allocate();
                try
                {
                    graph.Initialize(context, buffer, instance);
                    var evaluation = graph.EvaluateAsync(context, buffer, instance);
                    if (!evaluation.IsCompleted)
                    {
                        throw new InvalidOperationException("Preview evaluation must complete synchronously.");
                    }

                    evaluation.GetAwaiter().GetResult();
                    observations.Clear();
                    graph.Observe(context, buffer, instance, observations);
                }
                finally
                {
                    buffer.Release(instance);
                }

                foreach (var observation in observations)
                {
                    Store(observation, lowered, ports, pixels, named, x, y);
                }
            }
        }

        foreach (var (node, pixel) in pixels)
        {
            images[node] = new NodePreview(Size, Size, pixel);
        }

        foreach (var (name, pixel) in named)
        {
            materials[name] = new NodePreview(Size, Size, pixel);
        }
    }

    static string Generate(GraphDocument document)
    {
        try
        {
            return FragmentShaderGenerator.Generate(document).Source;
        }
        catch (NotSupportedException exception)
        {
            return exception.Message;
        }
    }

    // A material output is observed by its lowered variable, which carries the property's name; a node by its output port.
    static void Store(GraphObservation observation, GraphDocument lowered, Dictionary<ElementId, ElementId> ports,
        Dictionary<ElementId, uint[]> pixels, Dictionary<string, uint[]> named, int x, int y)
    {
        if (Pixel(observation.Value) is not { } packed)
        {
            return;
        }

        if (lowered.TryGetVariable(observation.Element, out var variable) && variable.Scope == VariableScope.Output)
        {
            Put(named, variable.Name, packed, x, y);
        }
        else if (ports.TryGetValue(observation.Element, out var node))
        {
            Put(pixels, node, packed, x, y);
        }
    }

    static void Put<TKey>(Dictionary<TKey, uint[]> images, TKey key, uint packed, int x, int y)
        where TKey : notnull
    {
        if (!images.TryGetValue(key, out var image))
        {
            images[key] = image = new uint[Size * Size];
        }

        image[y * Size + x] = packed;
    }

    static uint? Pixel(object? value) => value switch
    {
        Vector4 colour => NodePreview.Pack(colour.X, colour.Y, colour.Z, colour.W),
        Vector3 vector => NodePreview.Pack(vector.X, vector.Y, vector.Z),
        Vector2 vector => NodePreview.Pack(vector.X, vector.Y, 0),
        float scalar => NodePreview.Pack(scalar, scalar, scalar),
        _ => null
    };
}
