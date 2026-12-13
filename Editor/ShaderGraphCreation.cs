using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.Editor.ShaderGraph;

/// <summary>The asset browser's Create entries for a shader graph: a template graph and the material it bakes into.</summary>
public sealed class ShaderGraphCreation : IAssetCreationProvider
{
    /// <inheritdoc />
    public IReadOnlyList<AssetCreationKind> Kinds { get; }

    /// <param name="host">The graph editor host whose types the template graph and its material use.</param>
    public ShaderGraphCreation(GraphEditorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        Kinds =
        [
            Kind(host, "Lit Shader Graph", "NewLitShaderGraph", ShaderGraphTemplate.Lit),
            Kind(host, "Decal Shader Graph", "NewDecalShaderGraph", ShaderGraphTemplate.Decal),
            Kind(host, "Blank Shader Graph", "NewBlankShaderGraph", ShaderGraphTemplate.Blank),
        ];
    }

    static AssetCreationKind Kind(GraphEditorHost host, string label, string stem, ShaderGraphTemplate template) =>
        new(label, $"{stem}.dataasset") { Creator = directory => Create(host, directory, stem, template) };

    static string Create(GraphEditorHost host, string directory, string stem, ShaderGraphTemplate template)
    {
        var types = host.Types;
        var path = Path.Combine(directory, $"{stem}.dataasset");
        for (var index = 2; File.Exists(path); index++)
        {
            path = Path.Combine(directory, $"{stem}{index}.dataasset");
        }

        var graph = ShaderGraphAuthoring.CreateTemplate(types, template);
        Serializer.Save<DataAsset>(path, graph);
        ShaderGraphAssetFiles.BakeBesideGraph(types, graph, path);
        return path;
    }
}
