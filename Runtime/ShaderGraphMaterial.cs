using System.Collections.Generic;
using System.Linq;
using Turian.Engine.Graph;

namespace Turian.Engine.ShaderGraph;

/// <summary>Maps a material graph's evaluated outputs to the material's PBR properties.</summary>
public static class ShaderGraphMaterial
{
    /// <summary>
    /// Sets the base colour factor to the albedo's RGB with alpha 1. The graph's alpha is not used; alpha modes
    /// belong to the material.
    /// </summary>
    public static void ApplyAlbedo(MaterialAsset material, Vector4 albedo)
    {
        ArgumentNullException.ThrowIfNull(material);
        material.BaseColorFactor = new Vector4(albedo.X, albedo.Y, albedo.Z, 1f);
    }

    /// <summary>
    /// Evaluates <paramref name="graph"/> once with its default inputs and returns a material holding its outputs. Each
    /// output is named after the property it sets: <c>albedo</c>, <c>opacity</c>, <c>metallic</c>, <c>roughness</c>,
    /// <c>emissive</c>, or one of the texture references <c>baseColorTexture</c>, <c>metallicRoughnessTexture</c>,
    /// <c>normalTexture</c>, <c>occlusionTexture</c> and <c>emissiveTexture</c>. An <c>alphaCutoff</c> output selects the
    /// Mask alpha mode with that threshold.
    /// </summary>
    /// <exception cref="InvalidOperationException">The graph does not compile, or an output names no material property.</exception>
    public static MaterialAsset Bake(GraphTypes types, GraphAsset graph)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(graph);
        var instances = types.Instances(graph, out var diagnostics)
            ?? throw new InvalidOperationException(
                $"Graph {graph.GraphId} did not compile: {string.Join("; ", diagnostics.Select(static d => d.Message))}");
        // The bake reads factors at the origin facing up; a generated surface overrides them per pixel.
        instances.Context.Set(new SurfaceSample(Vector2.Zero, Vector3.Zero, Vector3.UnitY));
        var instance = instances.Start();
        try
        {
            instances.Evaluate(instance, 0);
            var values = new Dictionary<string, object?>();
            foreach (var output in instances.Document.Variables.Where(static v =>
                v.Scope == VariableScope.Output && v.Name != VertexShaderGenerator.OffsetOutput))
            {
                values[output.Name] = Read(instances, instance, output);
            }

            return ToMaterial(values);
        }
        finally
        {
            instances.Stop(instance);
        }
    }

    static object? Read(GraphInstances instances, InstanceHandle instance, GraphVariable output)
    {
        var compiled = instances.Graph;
        if (output.TypeId == ShaderGraphNodes.Colour.Id)
        {
            return compiled.ReadOutput<Vector4>(instances.Context, instances.Buffer, instance, output.Id);
        }

        if (output.TypeId == ShaderGraphNodes.Scalar.Id)
        {
            return compiled.ReadOutput<float>(instances.Context, instances.Buffer, instance, output.Id);
        }

        if (output.TypeId == ShaderGraphNodes.Texture.Id)
        {
            return compiled.ReadOutput<Guid>(instances.Context, instances.Buffer, instance, output.Id);
        }

        throw new InvalidOperationException($"Output {output.Name} has a type a material cannot hold.");
    }

    static MaterialAsset ToMaterial(Dictionary<string, object?> values)
    {
        var material = new MaterialAsset();
        if (values.TryGetValue("albedo", out var albedo))
        {
            ApplyAlbedo(material, (Vector4)albedo!);
        }

        foreach (var (name, value) in values)
        {
            switch (name)
            {
                case "albedo":
                case "shadingSteps":
                    break;
                case "opacity":
                    material.BaseColorFactor = new Vector4(
                        material.BaseColorFactor.X, material.BaseColorFactor.Y, material.BaseColorFactor.Z, (float)value!);
                    // An opacity below one blends; a cut-out (Mask) set by alphaCutoff wins, whichever output is read first.
                    if ((float)value! < 1f && material.AlphaMode == AlphaMode.Opaque)
                    {
                        material.AlphaMode = AlphaMode.Blend;
                    }

                    break;
                case "metallic":
                    material.MetallicFactor = (float)value!;
                    break;
                case "roughness":
                    material.RoughnessFactor = (float)value!;
                    break;
                case FragmentShaderGenerator.MaterialCutoffOutput:
                    material.AlphaMode = AlphaMode.Mask;
                    material.AlphaCutoff = (float)value!;
                    break;
                case "emissive":
                    var emissive = (Vector4)value!;
                    material.EmissiveFactor = new Vector3(emissive.X, emissive.Y, emissive.Z);
                    break;
                case "baseColorTexture":
                    material.BaseColorTexture = Texture(value);
                    break;
                case "metallicRoughnessTexture":
                    material.MetallicRoughnessTexture = Texture(value);
                    break;
                case "normalTexture":
                    material.NormalTexture = Texture(value);
                    break;
                case "occlusionTexture":
                    material.OcclusionTexture = Texture(value);
                    break;
                case "emissiveTexture":
                    material.EmissiveTexture = Texture(value);
                    break;
                default:
                    throw new InvalidOperationException($"Output {name} names no material property.");
            }
        }

        return material;
    }

    static AssetReference<TextureAsset>? Texture(object? value)
    {
        var id = (Guid)value!;
        return id == Guid.Empty ? null : new AssetReference<TextureAsset>(id);
    }
}
