using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.Editor.ShaderGraph;

/// <summary>Bakes a shader graph's material when the graph is saved; the graph stays saved when the bake fails.</summary>
/// <param name="host">The graph editor host whose types load the saved graph.</param>
public sealed class ShaderGraphBakeHook(GraphEditorHost host) : IGraphSaveHook
{
    /// <inheritdoc />
    public string? AfterSave(string path, GraphAsset asset)
    {
        var types = host.Types;
        if (!IsShaderGraph(types, asset))
        {
            return null;
        }

        try
        {
            ShaderGraphAssetFiles.BakeBesideGraph(types, asset, path);
            return null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or IOException)
        {
            return exception.Message;
        }
    }

    static bool IsShaderGraph(GraphTypes types, GraphAsset asset) =>
        asset.Load(types.Registry).Document is { } document && ShaderGraphViewDecorator.IsShaderGraph(document);
}
