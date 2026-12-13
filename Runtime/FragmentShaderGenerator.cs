using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Turian.Engine.ShaderGraph;

/// <summary>The surface function a graph compiles to, and the stages its generated shader needs.</summary>
/// <param name="Source">Slang defining <c>graphSurface</c>, or <c>graphDecal</c> when <see cref="IsDecal"/>.</param>
/// <param name="Stages">Stages the generated shader declares; the fragment stage is always present.</param>
/// <param name="ReadsSurface">True when the surface reads the UV, position, normal or time, so it must replace the standard shader.</param>
public sealed record GeneratedSurface(string Source, ShaderStages Stages, bool ReadsSurface)
{
    /// <summary>True when the graph reads the scene depth or decal position, so it is drawn as a decal, not a surface.</summary>
    public bool IsDecal => (Stages & ShaderStages.Decal) != 0;
}

/// <summary>
/// Turns a graph's fragment-stage nodes into the Slang surface function. Each node contributes the statements of its
/// <see cref="ShaderNode.Slang"/>, so the generated shader computes what the interpreter computes.
/// </summary>
public static class FragmentShaderGenerator
{
    internal static readonly Dictionary<StableId, ShaderNode> Definitions = SurfaceNodes.All.ToDictionary(static n => n.Type.Id);

    // The nodes that read per-pixel surface data; a graph without them keeps the standard shader and its textures.
    static readonly HashSet<StableId> SurfaceReaders =
    [
        SurfaceNodes.SurfaceUv.Type.Id,
        SurfaceNodes.WorldPosition.Type.Id,
        SurfaceNodes.WorldNormal.Type.Id,
        SurfaceNodes.Time.Type.Id,
    ];

    // The nodes that read the surface point itself; a decal may read time and depth but not these.
    static readonly HashSet<StableId> PixelReaders =
    [
        SurfaceNodes.SurfaceUv.Type.Id,
        SurfaceNodes.WorldPosition.Type.Id,
        SurfaceNodes.WorldNormal.Type.Id,
    ];

    /// <summary>The named outputs a surface carries, each with the value type it requires.</summary>
    static readonly Dictionary<string, StableId> SurfaceOutputs = new()
    {
        ["albedo"] = ShaderGraphNodes.Colour.Id,
        ["opacity"] = ShaderGraphNodes.Scalar.Id,
        ["metallic"] = ShaderGraphNodes.Scalar.Id,
        ["roughness"] = ShaderGraphNodes.Scalar.Id,
        ["emissive"] = ShaderGraphNodes.Colour.Id,
        ["shadingSteps"] = ShaderGraphNodes.Scalar.Id,
    };

    /// <summary>The output that sets the material's alpha cutoff; the baker reads it, the shader does not.</summary>
    public const string MaterialCutoffOutput = "alphaCutoff";

    /// <summary>
    /// Generates the surface function for a graph. Texture outputs are left out: they bind material texture slots, not
    /// surface values.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The graph uses a node, variable type or output the generated path does not support.
    /// </exception>
    public static GeneratedSurface Generate(GraphDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document = MaterialLowering.Lower(document);
        var emitter = new Emitter(document);
        var assignments = new List<string>();
        var written = new HashSet<string>();
        foreach (var output in document.Variables.Where(static v => v.Scope == VariableScope.Output))
        {
            // Texture, alpha cutoff and vertex offset outputs set material properties, not surface values.
            if (output.TypeId == ShaderGraphNodes.Texture.Id || output.Name == MaterialCutoffOutput
                || output.Name == VertexShaderGenerator.OffsetOutput)
            {
                continue;
            }

            if (!SurfaceOutputs.TryGetValue(output.Name, out var required) || required != output.TypeId)
            {
                throw new NotSupportedException($"Output {output.Name} names no surface value of its type.");
            }

            written.Add(output.Name);
            assignments.Add(Assignment(output.Name, output.TypeId, emitter.OutputValue(output)));
        }

        // Surface values no output node feeds keep their default: a surface with no opacity is opaque, the rest are zero.
        foreach (var (name, type) in SurfaceOutputs.Where(entry => !written.Contains(entry.Key)))
        {
            assignments.Add(Assignment(name, type, name == "opacity" ? "1.0" : Zero(type)));
        }

        var source = new StringBuilder();
        if ((emitter.Stages & ShaderStages.Vertex) != 0)
        {
            throw new NotSupportedException("A node that needs the vertex stage feeds a surface output.");
        }

        if (emitter.IsDecal && emitter.ReadsPixel)
        {
            throw new NotSupportedException("A decal cannot read the surface UV, position or normal.");
        }

        source.AppendLine(emitter.IsDecal
            ? "SurfaceValues graphDecal(float sceneDepth, float3 decalLocal, float time) {"
            : "SurfaceValues graphSurface(float2 uv, float3 worldPos, float3 worldNormal, float time) {");
        source.Append(emitter.Body);
        source.AppendLine("    SurfaceValues s;");
        foreach (var assignment in assignments)
        {
            source.AppendLine(assignment);
        }

        source.AppendLine("    return s;");
        source.AppendLine("}");
        return new GeneratedSurface(source.ToString(), emitter.Stages, emitter.ReadsSurface);
    }

    static string Assignment(string output, StableId type, string value)
    {
        var field = output == "shadingSteps" ? "steps" : output;
        var swizzle = type == ShaderGraphNodes.Colour.Id ? ".rgb" : string.Empty;
        return $"    s.{field} = {value}{swizzle};";
    }

    static string Literal(object? value, StableId type)
    {
        if (value is null)
        {
            return Zero(type);
        }

        return (value, type) switch
        {
            (float scalar, _) when type == ShaderGraphNodes.Scalar.Id => Float(scalar),
            (Vector4 colour, _) when type == ShaderGraphNodes.Colour.Id =>
                $"float4({Float(colour.X)}, {Float(colour.Y)}, {Float(colour.Z)}, {Float(colour.W)})",
            (Vector2 vector, _) when type == ShaderGraphNodes.Vector2Type.Id =>
                $"float2({Float(vector.X)}, {Float(vector.Y)})",
            (Vector3 vector, _) when type == ShaderGraphNodes.Vector3Type.Id =>
                $"float3({Float(vector.X)}, {Float(vector.Y)}, {Float(vector.Z)})",
            _ => throw new NotSupportedException($"A value of type {type} has no generated literal."),
        };
    }

    static string Zero(StableId type)
    {
        if (type == ShaderGraphNodes.Scalar.Id)
        {
            return "0.0";
        }

        return TypeName(type) switch
        {
            "float4" => "float4(0.0, 0.0, 0.0, 0.0)",
            "float3" => "float3(0.0, 0.0, 0.0)",
            _ => "float2(0.0, 0.0)",
        };
    }

    static string TypeName(StableId type)
    {
        if (type == ShaderGraphNodes.Scalar.Id)
        {
            return "float";
        }

        if (type == ShaderGraphNodes.Colour.Id)
        {
            return "float4";
        }

        if (type == ShaderGraphNodes.Vector2Type.Id)
        {
            return "float2";
        }

        if (type == ShaderGraphNodes.Vector3Type.Id)
        {
            return "float3";
        }

        throw new NotSupportedException($"A value of type {type} has no generated type; textures bind material slots.");
    }

    /// <summary>Formats a finite float as a Slang float literal in invariant culture.</summary>
    static string Float(float value)
    {
        if (!float.IsFinite(value))
        {
            throw new NotSupportedException($"A non-finite constant {value} has no generated literal.");
        }

        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') || text.Contains('e') ? text.Replace('E', 'e') : text + ".0";
    }

    /// <summary>Emits one statement per reached node, in dependency order, with a temporary per output port.</summary>
    internal sealed class Emitter(GraphDocument document)
    {
        readonly StringBuilder body = new();
        readonly Dictionary<ElementId, string> values = [];
        readonly Dictionary<ElementId, GraphNode> nodes = document.Nodes.ToDictionary(static n => n.Id);
        int temporaries;

        /// <summary>The statements that compute the reached nodes.</summary>
        public StringBuilder Body => body;

        /// <summary>Stages the reached nodes need, starting from the fragment stage.</summary>
        public ShaderStages Stages { get; private set; } = ShaderStages.Fragment;

        /// <summary>True once a reached node reads the UV, position, normal or time.</summary>
        public bool ReadsSurface { get; private set; }

        /// <summary>True once a reached node reads the UV, position or normal, which a decal may not.</summary>
        public bool ReadsPixel { get; private set; }

        /// <summary>True once a reached node needs the decal stage.</summary>
        public bool IsDecal => (Stages & ShaderStages.Decal) != 0;

        /// <summary>The expression of an output variable: its connected source, or its default when nothing feeds it.</summary>
        public string OutputValue(GraphVariable output)
        {
            var sink = document.Nodes.FirstOrDefault(n => n.TypeId == DataflowNodes.Output.Id &&
                n.Payload is VariableReference reference && reference.Variable == output.Id);
            var source = sink is null ? null : Source(sink.Ports[0]);
            return source is null ? Literal(output.DefaultValue, output.TypeId) : Value(source);
        }

        string Value(GraphPort port)
        {
            if (values.TryGetValue(port.Id, out var known))
            {
                return known;
            }

            var node = nodes[port.NodeId];
            if (node.TypeId == DataflowNodes.GetVariable.Id)
            {
                return ReadVariable(node);
            }

            if (!Definitions.TryGetValue(node.TypeId, out var definition))
            {
                throw new NotSupportedException($"Node type {node.TypeId} has no generated form yet.");
            }

            Stages |= definition.Stages;
            ReadsSurface |= SurfaceReaders.Contains(node.TypeId);
            ReadsPixel |= PixelReaders.Contains(node.TypeId);
            var replacements = new Dictionary<int, string>();
            for (var i = 0; i < node.Ports.Count; i++)
            {
                if (node.Ports[i].Direction != PortDirection.Input)
                {
                    continue;
                }

                var feed = Source(node.Ports[i]);
                replacements[i] = feed is null ? Zero(node.Ports[i].TypeId) : Value(feed);
            }

            for (var i = 0; i < node.Ports.Count; i++)
            {
                if (node.Ports[i].Direction != PortDirection.Output)
                {
                    continue;
                }

                var name = $"t{++temporaries}";
                body.AppendLine($"    {TypeName(node.Ports[i].TypeId)} {name};");
                replacements[i] = name;
                values[node.Ports[i].Id] = name;
            }

            body.AppendLine("    " + Substitute(definition.Slang, replacements));
            return values[port.Id];
        }

        string ReadVariable(GraphNode node)
        {
            var reference = node.Payload as VariableReference
                ?? throw new NotSupportedException("A variable read has no variable reference.");
            if (!document.TryGetVariable(reference.Variable, out var variable) || variable.Scope != VariableScope.Input)
            {
                throw new NotSupportedException("Only input variables can be read in a generated surface.");
            }

            var name = $"t{++temporaries}";
            body.AppendLine($"    {TypeName(variable.TypeId)} {name} = {Literal(variable.DefaultValue, variable.TypeId)};");
            values[node.Ports[0].Id] = name;
            return name;
        }

        GraphPort? Source(GraphPort input)
        {
            var edge = document.Edges.FirstOrDefault(e => e.Target == input.Id);
            return edge is null ? null : document.GetPort(edge.Source);
        }

        static string Substitute(string statement, Dictionary<int, string> replacements) =>
            Regex.Replace(statement, @"\{p(\d+)\}", match =>
                replacements[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)]);
    }
}
