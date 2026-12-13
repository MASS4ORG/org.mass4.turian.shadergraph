using System.IO;

namespace Turian.Engine.ShaderGraph;

/// <summary>Assembles the Slang of a generated fragment shader from its shared sections and a graph's surface.</summary>
public static class FragmentShaderSource
{
    /// <summary>Composes the shared declarations, the generated surface and the fragment stage into one Slang module.</summary>
    public static string Compose(GeneratedSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Common() + "\n" + surface.Source + "\n" + Fragment();
    }

    /// <summary>The shared declarations every generated surface builds on.</summary>
    internal static string Common() => Section("surfaceCommon.slang");

    /// <summary>The fragment stage: bindings, lighting and the entry point.</summary>
    internal static string Fragment() => Section("fragment.slang");

    internal static string Section(string name)
    {
        using var stream = typeof(FragmentShaderSource).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Shader section {name} is not embedded in the shader graph assembly.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
