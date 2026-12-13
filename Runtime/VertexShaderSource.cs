namespace Turian.Engine.ShaderGraph;

/// <summary>Assembles the Slang of a generated vertex shader from its shared sections and a graph's offset.</summary>
public static class VertexShaderSource
{
    /// <summary>Composes the shared declarations, the generated offset and the vertex stage into one Slang module.</summary>
    public static string Compose(GeneratedOffset offset)
    {
        ArgumentNullException.ThrowIfNull(offset);
        return FragmentShaderSource.Common() + "\n" + offset.Source + "\n" + FragmentShaderSource.Section("vertex.slang");
    }
}
