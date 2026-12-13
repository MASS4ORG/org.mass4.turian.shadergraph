namespace Turian.Engine.ShaderGraph;

/// <summary>Assembles the Slang of a generated decal shader from its shared sections and a graph's decal function.</summary>
public static class DecalShaderSource
{
    /// <summary>Composes the shared declarations, the generated decal function and the decal stage into one Slang module.</summary>
    /// <exception cref="ArgumentException">The generated surface is not a decal.</exception>
    public static string Compose(GeneratedSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (!surface.IsDecal)
        {
            throw new ArgumentException("The generated surface is not a decal.", nameof(surface));
        }

        return FragmentShaderSource.Common() + "\n" + surface.Source + "\n" + FragmentShaderSource.Section("decal.slang");
    }
}
