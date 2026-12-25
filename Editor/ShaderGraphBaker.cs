using Slangc.NET;

namespace Turian.Engine.ShaderGraph.Compiler;

/// <summary>
/// Bakes a shader graph into a material: the named outputs set the material properties, and the generated surface and
/// vertex offset compile to SPIR-V programs the runtime loads. Runs at bake time only; the game never compiles shaders.
/// </summary>
public static class ShaderGraphBaker
{
    /// <summary>Bakes the graph's material properties and its compiled programs.</summary>
    /// <exception cref="InvalidOperationException">The graph does not compile, or an output names no material property.</exception>
    /// <exception cref="NotSupportedException">The graph uses a node or output the generated shaders do not support yet.</exception>
    public static MaterialAsset Bake(GraphTypes types, GraphAsset graph)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(graph);
        var material = ShaderGraphMaterial.Bake(types, graph);
        var document = types.Instances(graph, out _)?.Document
            ?? throw new InvalidOperationException("The graph does not compile.");
        var generated = FragmentShaderGenerator.Generate(document);
        var offset = VertexShaderGenerator.Generate(document);

        if (generated.IsDecal)
        {
            // A decal is a box placed by the host, so the graph cannot move its vertices.
            if (offset is not null)
            {
                throw new NotSupportedException("A decal cannot move vertices.");
            }

            material.DecalProgram = new DecalProgram(CompileDecalVertex(generated), CompileDecalFragment(generated));
            return material;
        }

        // A graph that reads the surface or moves vertices replaces the standard shader. Any other graph keeps it, so
        // its material textures still apply.
        if (generated.ReadsSurface || offset is not null)
        {
            material.SurfaceProgram = new SurfaceProgram(
                CompileFragment(generated), offset is null ? null : CompileVertex(offset), CompileDepth(generated));
        }

        return material;
    }

    /// <summary>Compiles the decal stage's fragment shader of a generated decal to SPIR-V with the pinned Slang compiler.</summary>
    /// <exception cref="InvalidOperationException">The compiler rejects the generated source.</exception>
    public static byte[] CompileDecalFragment(GeneratedSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Compile(DecalShaderSource.Compose(surface), "decalPsMain", "fragment");
    }

    /// <summary>Compiles the decal stage's vertex shader, which places the box corners, to SPIR-V.</summary>
    /// <exception cref="InvalidOperationException">The compiler rejects the generated source.</exception>
    public static byte[] CompileDecalVertex(GeneratedSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Compile(DecalShaderSource.Compose(surface), "decalVsMain", "vertex");
    }

    /// <summary>Compiles the composed fragment shader of a generated surface to SPIR-V with the pinned Slang compiler.</summary>
    /// <exception cref="InvalidOperationException">The compiler rejects the generated source.</exception>
    public static byte[] CompileFragment(GeneratedSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Compile(FragmentShaderSource.Compose(surface), "psMain", "fragment");
    }

    /// <summary>Compiles the stage a generated surface draws the geometry prepass and masked shadow maps with.</summary>
    /// <exception cref="InvalidOperationException">The compiler rejects the generated source.</exception>
    public static byte[] CompileDepth(GeneratedSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        return Compile(FragmentShaderSource.Compose(surface), "depthPsMain", "fragment");
    }

    /// <summary>Compiles the composed vertex shader of a generated offset to SPIR-V with the pinned Slang compiler.</summary>
    /// <exception cref="InvalidOperationException">The compiler rejects the generated source.</exception>
    public static byte[] CompileVertex(GeneratedOffset offset)
    {
        ArgumentNullException.ThrowIfNull(offset);
        return Compile(VertexShaderSource.Compose(offset), "vsMain", "vertex");
    }

    static byte[] Compile(string source, string entry, string stage)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"turian-surface-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"{stage}.slang");
        try
        {
            File.WriteAllText(file, source);
            return SlangCompiler.Compile(
            [
                file, "-target", "spirv", "-profile", "spirv_1_5", "-entry", entry, "-stage", stage,
            ]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
