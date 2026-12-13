using Turian.Engine.Graph;

namespace Turian.Engine.ShaderGraph;

/// <summary>
/// The shader domain of a material graph: the value types, the surface inputs and the fragment-stage nodes in
/// <see cref="SurfaceNodes"/>. A graph sets each material property through its Fragment and Vertex nodes
/// (<see cref="MaterialNodes"/>), which lower to the outputs <see cref="ShaderGraphMaterial"/> maps to the material.
/// </summary>
public sealed class ShaderGraphNodes : IDataflowModule, IGraphLowering
{
    /// <summary>Scalar values, as single-precision floats.</summary>
    public static PortType Scalar { get; } = new(Id(0x001), "scalar") { ValueSerializer = ScalarSerializer.Instance };

    /// <summary>Colour values, as RGBA vectors in linear space.</summary>
    public static PortType Colour { get; } = new(Id(0x002), "color") { ValueSerializer = ColourSerializer.Instance };

    /// <summary>Texture references, as the GUID of a texture asset; <see cref="Guid.Empty"/> means none.</summary>
    public static PortType Texture { get; } = new(Id(0x003), "texture") { ValueSerializer = TextureSerializer.Instance };

    /// <summary>Two-component vectors, such as texture coordinates.</summary>
    public static PortType Vector2Type { get; } = new(Id(0x004), "vector2") { ValueSerializer = Vector2Serializer.Instance };

    /// <summary>Three-component vectors, such as world positions and normals.</summary>
    public static PortType Vector3Type { get; } = new(Id(0x005), "vector3") { ValueSerializer = Vector3Serializer.Instance };

    /// <summary>Output of the single-output nodes.</summary>
    public static StableId OutKey { get; } = Id(0x100);

    /// <summary>First input of the two-input nodes, and the first colour of the mix node.</summary>
    public static StableId AKey { get; } = Id(0x101);

    /// <summary>Second input of the two-input nodes, and the second colour of the mix node.</summary>
    public static StableId BKey { get; } = Id(0x102);

    /// <summary>The blend factor of the mix node.</summary>
    public static StableId FactorKey { get; } = Id(0x103);

    /// <summary>X output of the split nodes, and the X input of the combine node.</summary>
    public static StableId XKey { get; } = Id(0x104);

    /// <summary>Y output of the split nodes, and the Y input of the combine node.</summary>
    public static StableId YKey { get; } = Id(0x105);

    /// <summary>Z output of the split node, and the Z input of the combine node.</summary>
    public static StableId ZKey { get; } = Id(0x106);

    /// <summary>Third input of the three-input nodes.</summary>
    public static StableId CKey { get; } = Id(0x107);

    /// <summary>The scale node, multiplying a colour by a scalar.</summary>
    public static NodeType Scale => SurfaceNodes.Scale.Type;

    /// <summary>The mix node, blending two colours by a scalar.</summary>
    public static NodeType Mix => SurfaceNodes.Mix.Type;

    /// <inheritdoc />
    public void Register(GraphTypeRegistry registry)
    {
        registry.PortTypes.Register(Scalar);
        registry.PortTypes.Register(Colour);
        registry.PortTypes.Register(Texture);
        registry.PortTypes.Register(Vector2Type);
        registry.PortTypes.Register(Vector3Type);
        registry.NodeTypes.Register(MaterialNodes.Fragment);
        registry.NodeTypes.Register(MaterialNodes.Vertex);
        foreach (var node in SurfaceNodes.All)
        {
            registry.NodeTypes.Register(node.Type);
        }
    }

    /// <inheritdoc />
    public GraphDocument Lower(GraphDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return MaterialLowering.Lower(document);
    }

    /// <inheritdoc />
    public void ConfigureDataflow(DataflowSemantics semantics)
    {
        _ = semantics
            .AddValueType<float>(Scalar.Id)
            .AddValueType<Vector4>(Colour.Id)
            .AddValueType<Guid>(Texture.Id)
            .AddValueType<Vector2>(Vector2Type.Id)
            .AddValueType<Vector3>(Vector3Type.Id);
        foreach (var node in SurfaceNodes.All)
        {
            _ = semantics.AddNode(node.Type.Id, node.Behaviour);
        }
    }

    /// <summary>Derives a stable identifier in the shader-graph range from its last value.</summary>
    internal static StableId Id(int value) => new(new Guid($"7d2e0000-0000-4000-8000-{value:x12}"));

    sealed class ScalarSerializer : IValueSerializer
    {
        public static ScalarSerializer Instance { get; } = new();

        public void Write(Utf8JsonWriter writer, object? value) => writer.WriteNumberValue((float)value!);

        public object? Read(JsonElement element) => element.GetSingle();
    }

    sealed class ColourSerializer : IValueSerializer
    {
        public static ColourSerializer Instance { get; } = new();

        public void Write(Utf8JsonWriter writer, object? value)
        {
            var colour = (Vector4)value!;
            writer.WriteStartArray();
            writer.WriteNumberValue(colour.X);
            writer.WriteNumberValue(colour.Y);
            writer.WriteNumberValue(colour.Z);
            writer.WriteNumberValue(colour.W);
            writer.WriteEndArray();
        }

        public object? Read(JsonElement element) => new Vector4(
            element[0].GetSingle(), element[1].GetSingle(), element[2].GetSingle(), element[3].GetSingle());
    }

    sealed class TextureSerializer : IValueSerializer
    {
        public static TextureSerializer Instance { get; } = new();

        public void Write(Utf8JsonWriter writer, object? value) => writer.WriteStringValue((Guid)value!);

        public object? Read(JsonElement element) => element.GetGuid();
    }

    sealed class Vector2Serializer : IValueSerializer
    {
        public static Vector2Serializer Instance { get; } = new();

        public void Write(Utf8JsonWriter writer, object? value)
        {
            var v = (Vector2)value!;
            writer.WriteStartArray();
            writer.WriteNumberValue(v.X);
            writer.WriteNumberValue(v.Y);
            writer.WriteEndArray();
        }

        public object? Read(JsonElement element) => new Vector2(element[0].GetSingle(), element[1].GetSingle());
    }

    sealed class Vector3Serializer : IValueSerializer
    {
        public static Vector3Serializer Instance { get; } = new();

        public void Write(Utf8JsonWriter writer, object? value)
        {
            var v = (Vector3)value!;
            writer.WriteStartArray();
            writer.WriteNumberValue(v.X);
            writer.WriteNumberValue(v.Y);
            writer.WriteNumberValue(v.Z);
            writer.WriteEndArray();
        }

        public object? Read(JsonElement element) =>
            new Vector3(element[0].GetSingle(), element[1].GetSingle(), element[2].GetSingle());
    }
}
