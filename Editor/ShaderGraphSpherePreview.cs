using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Turian.Engine.ShaderGraph.Compiler;

namespace Turian.Editor.ShaderGraph;

/// <summary>
/// The baked material of a graph, shaded on a sphere the way the asset browser draws it. The render is redone only when
/// the material file changes, so a save shows the new bake and nothing else redraws it.
/// </summary>
/// <param name="services">The studio's services: the render backend, its device, the preview catalog and the assets.</param>
public sealed class ShaderGraphSpherePreview(IServiceProvider services) : IDisposable
{
    /// <summary>The sphere's longest side in pixels.</summary>
    public const int Size = 256;

    IAssetThumbnailRenderer? renderer;
    string? materialPath;
    DateTime written;
    SKImage? image;

    /// <summary>The sphere for the graph at <paramref name="graphPath"/>, or null when it has no baked material yet.</summary>
    /// <param name="graphPath">The graph asset's file.</param>
    public SKImage? Image(string? graphPath)
    {
        var path = graphPath is null ? null : ShaderGraphAssetFiles.MaterialPathOf(graphPath);
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        var stamp = File.GetLastWriteTimeUtc(path);
        if (path == materialPath && stamp == written)
        {
            return image;
        }

        image?.Dispose();
        image = Render(path);
        materialPath = path;
        written = stamp;
        return image;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        image?.Dispose();
        renderer?.Dispose();
    }

    SKImage? Render(string path)
    {
        var backend = services.GetService<IEditorRenderBackend>();
        var device = services.GetService<IRenderDevice>();
        var assets = services.GetService<AssetDatabase>();
        var catalog = services.GetService<AssetPreviewCatalog>();
        if (backend is null || device is null || assets is null || catalog is null)
        {
            return null;
        }

        renderer ??= backend.CreateThumbnailRenderer(device, assets, catalog);
        var material = Serializer.Load<MaterialAsset>(path);
        var entry = new AssetEntry(path, false, material, Path.GetDirectoryName(path));
        return renderer.Render(entry, Size) is { } raster ? ToSkImage(raster) : null;
    }

    // A copy of the premultiplied BGRA pixels, which the caller's image owns.
    static SKImage ToSkImage(RasterImage raster)
    {
        var info = new SKImageInfo(raster.Width, raster.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(raster.Pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            using var pixmap = new SKPixmap(info, handle.AddrOfPinnedObject(), info.RowBytes);
            return SKImage.FromPixelCopy(pixmap);
        }
        finally
        {
            handle.Free();
        }
    }
}
