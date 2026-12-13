namespace Turian.Engine.ShaderGraph.Compiler;

/// <summary>The material a shader graph asset bakes into, written beside the graph.</summary>
public static class ShaderGraphAssetFiles
{
    /// <summary>The material a graph bakes into: the graph's file name with the material extension, beside it.</summary>
    /// <param name="graphPath">The graph asset's file.</param>
    public static string MaterialPathOf(string graphPath) => Path.ChangeExtension(graphPath, ".material");

    /// <summary>
    /// Bakes <paramref name="graph"/> and writes the material beside <paramref name="graphPath"/>. An existing material
    /// keeps its id and path, so the references to it stay valid; a new one gets a fresh id shared with its meta.
    /// </summary>
    /// <exception cref="InvalidOperationException">The graph does not compile.</exception>
    /// <exception cref="NotSupportedException">The graph uses something the generated shaders cannot do yet.</exception>
    public static MaterialAsset BakeBesideGraph(GraphTypes types, GraphAsset graph, string graphPath)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentException.ThrowIfNullOrWhiteSpace(graphPath);
        var material = ShaderGraphBaker.Bake(types, graph);
        var path = MaterialPathOf(graphPath);
        var existing = File.Exists(path) ? Serializer.Load<MaterialAsset>(path) : null;
        material.Id = existing?.Id ?? Guid.NewGuid();
        material.RelativePath = existing?.RelativePath ?? string.Empty;
        Serializer.Save<MaterialAsset>(path, material);
        if (existing is null)
        {
            // The meta holds only the identity; the bake itself belongs in the content file, not repeated here.
            Serializer.Save<MaterialAsset>($"{path}.meta", new MaterialAsset { Id = material.Id, RelativePath = material.RelativePath });
        }

        return material;
    }
}
