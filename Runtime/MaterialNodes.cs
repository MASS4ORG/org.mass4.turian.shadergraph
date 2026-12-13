using System.Collections.Generic;
using System.Linq;

namespace Turian.Engine.ShaderGraph;

/// <summary>
/// One material property a material node input sets. The name is the material output the baker and the generator read,
/// so a graph lowers to them unchanged.
/// </summary>
/// <param name="Name">The material property, such as <c>albedo</c>.</param>
/// <param name="Label">The input's title on the node.</param>
/// <param name="Key">The input port's key.</param>
/// <param name="Type">The input port's type.</param>
/// <param name="Default">The value when nothing is connected, or null when the property stays unset until authored.</param>
public sealed record MaterialSlot(string Name, string Label, StableId Key, PortType Type, object? Default);

/// <summary>
/// The material node of a shader graph: a Fragment node with one input per material property, each with a default the
/// author edits on the node, and a Vertex node that takes the vertex offset. A graph wires its surface into these
/// inputs; <see cref="MaterialLowering"/> turns them into the material outputs the baker reads.
/// </summary>
public static class MaterialNodes
{
    /// <summary>The Fragment node's inputs, one per material property, in the order the node shows them.</summary>
    public static IReadOnlyList<MaterialSlot> FragmentSlots { get; } =
    [
        new("albedo", "Base Color", ShaderGraphNodes.Id(0x410), ShaderGraphNodes.Colour, Vector4.One),
        new("opacity", "Alpha", ShaderGraphNodes.Id(0x411), ShaderGraphNodes.Scalar, 1f),
        new("alphaCutoff", "Alpha Cutoff", ShaderGraphNodes.Id(0x412), ShaderGraphNodes.Scalar, null),
        new("metallic", "Metallic", ShaderGraphNodes.Id(0x413), ShaderGraphNodes.Scalar, 0f),
        new("roughness", "Roughness", ShaderGraphNodes.Id(0x414), ShaderGraphNodes.Scalar, 1f),
        new("emissive", "Emission", ShaderGraphNodes.Id(0x415), ShaderGraphNodes.Colour, Vector4.Zero),
        new("shadingSteps", "Shading Steps", ShaderGraphNodes.Id(0x416), ShaderGraphNodes.Scalar, 0f),
        new("baseColorTexture", "Base Color Texture", ShaderGraphNodes.Id(0x417), ShaderGraphNodes.Texture, Guid.Empty),
        new("metallicRoughnessTexture", "Metallic Roughness Texture", ShaderGraphNodes.Id(0x418), ShaderGraphNodes.Texture,
            Guid.Empty),
        new("normalTexture", "Normal Texture", ShaderGraphNodes.Id(0x419), ShaderGraphNodes.Texture, Guid.Empty),
        new("occlusionTexture", "Occlusion Texture", ShaderGraphNodes.Id(0x41A), ShaderGraphNodes.Texture, Guid.Empty),
        new("emissiveTexture", "Emission Texture", ShaderGraphNodes.Id(0x41B), ShaderGraphNodes.Texture, Guid.Empty),
    ];

    /// <summary>The Vertex node's input: the vertex offset, which the generated vertex shader reads.</summary>
    public static MaterialSlot VertexSlot { get; } =
        new(VertexShaderGenerator.OffsetOutput, "Position Offset", ShaderGraphNodes.Id(0x420), ShaderGraphNodes.Vector3Type, null);

    /// <summary>The Fragment node. Its payload holds the defaults the author set; an unset property is absent.</summary>
    public static NodeType Fragment { get; } = new(ShaderGraphNodes.Id(0x400), "Fragment",
        [.. FragmentSlots.Select(static slot => PortDeclaration.Input(slot.Key, slot.Label, slot.Type.Id))])
    {
        PayloadSerializer = new PayloadSerializer(FragmentSlots),
    };

    /// <summary>The Vertex node. It has one input, the vertex offset, and its payload holds nothing.</summary>
    public static NodeType Vertex { get; } = new(ShaderGraphNodes.Id(0x401), "Vertex",
        [PortDeclaration.Input(VertexSlot.Key, VertexSlot.Label, VertexSlot.Type.Id)])
    {
        PayloadSerializer = new PayloadSerializer([VertexSlot]),
    };

    /// <summary>Finds the slot of a material property, on either node.</summary>
    /// <param name="name">The material property, such as <c>albedo</c>.</param>
    public static MaterialSlot? SlotNamed(string name) =>
        FragmentSlots.Concat([VertexSlot]).FirstOrDefault(slot => slot.Name == name);

    /// <summary>The payload a new Fragment node starts with: every property that has a default.</summary>
    public static IReadOnlyDictionary<string, object?> DefaultPayload() =>
        FragmentSlots.Where(static slot => slot.Default is not null).ToDictionary(static slot => slot.Name, static slot => slot.Default);

    /// <summary>The payload with one property set, or cleared when the value is null.</summary>
    /// <param name="payload">The node's payload as it is now.</param>
    /// <param name="name">The material property.</param>
    /// <param name="value">The new value, or null to unset it.</param>
    public static IReadOnlyDictionary<string, object?> With(object? payload, string name, object? value)
    {
        var values = payload is IReadOnlyDictionary<string, object?> current
            ? current.ToDictionary(static pair => pair.Key, static pair => pair.Value)
            : new Dictionary<string, object?>();
        if (value is null)
        {
            _ = values.Remove(name);
        }
        else
        {
            values[name] = value;
        }

        return values;
    }

    /// <summary>The zero value of a material type: the value a property takes when an authored output has no default.</summary>
    /// <param name="type">The port type.</param>
    public static object Zero(StableId type)
    {
        if (type == ShaderGraphNodes.Colour.Id)
        {
            return Vector4.Zero;
        }

        if (type == ShaderGraphNodes.Vector3Type.Id)
        {
            return Vector3.Zero;
        }

        return type == ShaderGraphNodes.Texture.Id ? Guid.Empty : 0f;
    }

    /// <summary>Writes the properties that have values, and reads them back by name through each port type's serializer.</summary>
    sealed class PayloadSerializer(IReadOnlyList<MaterialSlot> slots) : IValueSerializer
    {
        public void Write(Utf8JsonWriter writer, object? value)
        {
            var values = (IReadOnlyDictionary<string, object?>)value!;
            writer.WriteStartObject();
            foreach (var slot in slots)
            {
                if (values.TryGetValue(slot.Name, out var item) && item is not null)
                {
                    writer.WritePropertyName(slot.Name);
                    slot.Type.ValueSerializer!.Write(writer, item);
                }
            }

            writer.WriteEndObject();
        }

        public object? Read(JsonElement element)
        {
            var values = new Dictionary<string, object?>();
            foreach (var slot in slots)
            {
                if (element.TryGetProperty(slot.Name, out var item))
                {
                    values[slot.Name] = slot.Type.ValueSerializer!.Read(item);
                }
            }

            return values;
        }
    }
}
