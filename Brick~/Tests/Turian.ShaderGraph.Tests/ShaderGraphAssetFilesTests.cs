using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.ShaderGraph.Tests;

/// <summary>A new shader graph starts with a tint wired to the albedo, and saving it writes the material beside it.</summary>
public sealed class ShaderGraphAssetFilesTests
{
    /// <summary>The starter tint, white by default, reaches the albedo.</summary>
    [Fact]
    public void Starter_BakesItsTintIntoTheAlbedo()
    {
        var types = new GraphTypes([new ShaderGraphNodes()]);

        var material = ShaderGraphMaterial.Bake(types, ShaderGraphAuthoring.CreateStarter(types));

        Assert.Equal(Vector4.One, material.BaseColorFactor);
    }

    /// <summary>A new material gets a content file and a meta file with the same id.</summary>
    [Fact]
    public void BakeBesideGraph_NewMaterial_WritesContentAndMetaWithOneId()
    {
        var directory = Directory.CreateTempSubdirectory("shadergraph-files").FullName;
        try
        {
            var types = new GraphTypes([new ShaderGraphNodes()]);
            var graph = ShaderGraphAuthoring.CreateStarter(types);
            var graphPath = Path.Combine(directory, "tint.dataasset");
            Serializer.Save<DataAsset>(graphPath, graph);

            ShaderGraphAssetFiles.BakeBesideGraph(types, graph, graphPath);

            var materialPath = ShaderGraphAssetFiles.MaterialPathOf(graphPath);
            Assert.Equal(Path.Combine(directory, "tint.material"), materialPath);
            var content = Serializer.Load<MaterialAsset>(materialPath);
            var meta = Serializer.Load<MaterialAsset>($"{materialPath}.meta");
            Assert.NotNull(content);
            Assert.Equal(content.Id, meta?.Id);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Re-baking keeps the material id, so references to the material stay valid.</summary>
    [Fact]
    public void BakeBesideGraph_ExistingMaterial_KeepsItsId()
    {
        var directory = Directory.CreateTempSubdirectory("shadergraph-files").FullName;
        try
        {
            var types = new GraphTypes([new ShaderGraphNodes()]);
            var graph = ShaderGraphAuthoring.CreateStarter(types);
            var graphPath = Path.Combine(directory, "tint.dataasset");
            Serializer.Save<DataAsset>(graphPath, graph);
            ShaderGraphAssetFiles.BakeBesideGraph(types, graph, graphPath);
            var first = Serializer.Load<MaterialAsset>(ShaderGraphAssetFiles.MaterialPathOf(graphPath));

            ShaderGraphAssetFiles.BakeBesideGraph(types, graph, graphPath);

            var second = Serializer.Load<MaterialAsset>(ShaderGraphAssetFiles.MaterialPathOf(graphPath));
            Assert.Equal(first?.Id, second?.Id);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
