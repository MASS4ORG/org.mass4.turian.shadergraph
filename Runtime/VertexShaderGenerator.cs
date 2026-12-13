using System.Linq;
using System.Text;

namespace Turian.Engine.ShaderGraph;

/// <summary>The offset function a graph compiles to: the Slang that moves a vertex in world space.</summary>
/// <param name="Source">Slang defining <c>float3 graphOffset(float2, float3, float3, float)</c>.</param>
public sealed record GeneratedOffset(string Source);

/// <summary>
/// Turns a graph's <c>vertexOffset</c> output into the Slang offset function of a generated vertex stage. It reads the
/// same surface inputs as the fragment stage, with the vertex's own position and normal in world space.
/// </summary>
public static class VertexShaderGenerator
{
    /// <summary>The output that moves vertices; its value is a world-space offset.</summary>
    public const string OffsetOutput = "vertexOffset";

    /// <summary>Generates the offset function, or null when the graph moves no vertices.</summary>
    /// <exception cref="NotSupportedException">The output is not a vector3, or the graph uses a node with no generated form.</exception>
    public static GeneratedOffset? Generate(GraphDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Variables.FirstOrDefault(v => v.Scope == VariableScope.Output && v.Name == OffsetOutput) is not { } output)
        {
            return null;
        }

        if (output.TypeId != ShaderGraphNodes.Vector3Type.Id)
        {
            throw new NotSupportedException($"Output {OffsetOutput} must be a vector3.");
        }

        var emitter = new FragmentShaderGenerator.Emitter(document);
        var value = emitter.OutputValue(output);
        var source = new StringBuilder();
        source.AppendLine("float3 graphOffset(float2 uv, float3 worldPos, float3 worldNormal, float time) {");
        source.Append(emitter.Body);
        source.AppendLine($"    return {value};");
        source.AppendLine("}");
        return new GeneratedOffset(source.ToString());
    }
}
