using System.Collections.Generic;

namespace Turian.Engine.ShaderGraph;

/// <summary>Programmable stages a node needs from the generated shader.</summary>
[Flags]
public enum ShaderStages
{
    /// <summary>No stage: the node computes from its inputs alone and runs in any stage.</summary>
    None = 0,

    /// <summary>The vertex stage; a node that needs it makes the generated shader replace the standard vertex shader.</summary>
    Vertex = 1,

    /// <summary>The fragment stage, where the surface is computed.</summary>
    Fragment = 2,

    /// <summary>
    /// The decal stage: a graph that reads the scene depth or the decal's local position is a decal. It is drawn as a
    /// box after the scene, blended over what is behind it, and cannot read the surface.
    /// </summary>
    Decal = 4,
}

/// <summary>
/// A node type with its interpreter behaviour and the Slang statements that compute the same outputs. Both come from
/// one definition so the interpreter and the generated shader cannot drift apart silently.
/// </summary>
/// <param name="Type">The node type the graph stores.</param>
/// <param name="Behaviour">Evaluates the node in the interpreter.</param>
/// <param name="Slang">Statements that write the outputs; <c>{pN}</c> is port N in declaration order.</param>
/// <param name="Stages">Stages the node needs from the generated shader.</param>
public sealed record ShaderNode(NodeType Type, IDataflowNode Behaviour, string Slang, ShaderStages Stages = ShaderStages.None);

/// <summary>
/// The fragment-stage node set: surface inputs, scalar and vector arithmetic, value noise and the colour nodes. Every
/// node is defined against the MASS4.Graph dataflow model, with stable IDs in the shader-graph range.
/// </summary>
public static class SurfaceNodes
{
    /// <summary>Multiplies a colour by a scalar, component-wise including alpha.</summary>
    public static ShaderNode Scale { get; } = Define(0x201, "Scale",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "color", ShaderGraphNodes.Colour.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "factor", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Colour.Id)],
        static c => c.Write(2, c.Read<Vector4>(0) * c.Read<float>(1)),
        "{p2} = {p0} * {p1};");

    /// <summary>Blends A into B by the factor: A at 0, B at 1, component-wise including alpha.</summary>
    public static ShaderNode Mix { get; } = Define(0x202, "Mix",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "a", ShaderGraphNodes.Colour.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "b", ShaderGraphNodes.Colour.Id),
            PortDeclaration.Input(ShaderGraphNodes.FactorKey, "factor", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Colour.Id)],
        static c => c.Write(3, Vector4.Lerp(c.Read<Vector4>(0), c.Read<Vector4>(1), c.Read<float>(2))),
        "{p3} = lerp({p0}, {p1}, {p2});");

    /// <summary>The surface's texture coordinates, supplied by the host for each evaluated sample.</summary>
    public static ShaderNode SurfaceUv { get; } = Define(0x210, "Surface UV",
        [PortDeclaration.Output(ShaderGraphNodes.OutKey, "uv", ShaderGraphNodes.Vector2Type.Id)],
        static c => c.Write(0, c.Evaluation.Get<SurfaceSample>().Uv),
        "{p0} = uv;", ShaderStages.Fragment, typeof(SurfaceSample));

    /// <summary>The surface's world-space position, supplied by the host for each evaluated sample.</summary>
    public static ShaderNode WorldPosition { get; } = Define(0x211, "World position",
        [PortDeclaration.Output(ShaderGraphNodes.OutKey, "position", ShaderGraphNodes.Vector3Type.Id)],
        static c => c.Write(0, c.Evaluation.Get<SurfaceSample>().Position),
        "{p0} = worldPos;", ShaderStages.Fragment, typeof(SurfaceSample));

    /// <summary>The surface's world-space normal, supplied by the host for each evaluated sample.</summary>
    public static ShaderNode WorldNormal { get; } = Define(0x212, "World normal",
        [PortDeclaration.Output(ShaderGraphNodes.OutKey, "normal", ShaderGraphNodes.Vector3Type.Id)],
        static c => c.Write(0, c.Evaluation.Get<SurfaceSample>().Normal),
        "{p0} = worldNormal;", ShaderStages.Fragment, typeof(SurfaceSample));

    /// <summary>Adds two scalars.</summary>
    public static ShaderNode Add { get; } = Scalar2(0x220, "Add", "{p2} = {p0} + {p1};",
        static (a, b) => a + b);

    /// <summary>Subtracts the second scalar from the first.</summary>
    public static ShaderNode Subtract { get; } = Scalar2(0x221, "Subtract", "{p2} = {p0} - {p1};",
        static (a, b) => a - b);

    /// <summary>Multiplies two scalars.</summary>
    public static ShaderNode Multiply { get; } = Scalar2(0x222, "Multiply", "{p2} = {p0} * {p1};",
        static (a, b) => a * b);

    /// <summary>The fractional part, x − floor(x), so it stays in [0, 1).</summary>
    public static ShaderNode Fract { get; } = Scalar1(0x223, "Fract", "{p1} = {p0} - floor({p0});",
        static x => x - MathF.Floor(x));

    /// <summary>The largest integer not above the input.</summary>
    public static ShaderNode Floor { get; } = Scalar1(0x224, "Floor", "{p1} = floor({p0});",
        static x => MathF.Floor(x));

    /// <summary>The absolute value.</summary>
    public static ShaderNode Abs { get; } = Scalar1(0x225, "Abs", "{p1} = abs({p0});",
        static x => MathF.Abs(x));

    /// <summary>Zero below the edge and one at or above it.</summary>
    public static ShaderNode Step { get; } = Define(0x226, "Step",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "edge", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "x", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(2, c.Read<float>(1) >= c.Read<float>(0) ? 1f : 0f),
        "{p2} = step({p0}, {p1});");

    /// <summary>Hermite ramp from zero at edge0 to one at edge1, clamped outside. Equal edges are not comparable.</summary>
    public static ShaderNode Smoothstep { get; } = Define(0x227, "Smoothstep",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "edge0", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "edge1", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Input(ShaderGraphNodes.CKey, "x", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(3, Hermite(c.Read<float>(0), c.Read<float>(1), c.Read<float>(2))),
        "{p3} = smoothstep({p0}, {p1}, {p2});");

    /// <summary>The dot product of two vectors.</summary>
    public static ShaderNode Dot3 { get; } = Define(0x230, "Dot",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "a", ShaderGraphNodes.Vector3Type.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "b", ShaderGraphNodes.Vector3Type.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(2, Vector3.Dot(c.Read<Vector3>(0), c.Read<Vector3>(1))),
        "{p2} = dot({p0}, {p1});");

    /// <summary>Splits a vector into its three components.</summary>
    public static ShaderNode Split3 { get; } = Define(0x231, "Split",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "v", ShaderGraphNodes.Vector3Type.Id),
            PortDeclaration.Output(ShaderGraphNodes.XKey, "x", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.YKey, "y", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.ZKey, "z", ShaderGraphNodes.Scalar.Id)],
        static c =>
        {
            var v = c.Read<Vector3>(0);
            c.Write(1, v.X);
            c.Write(2, v.Y);
            c.Write(3, v.Z);
        },
        "{p1} = {p0}.x; {p2} = {p0}.y; {p3} = {p0}.z;");

    /// <summary>Splits a two-component vector into its components.</summary>
    public static ShaderNode Split2 { get; } = Define(0x232, "Split 2",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "v", ShaderGraphNodes.Vector2Type.Id),
            PortDeclaration.Output(ShaderGraphNodes.XKey, "x", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.YKey, "y", ShaderGraphNodes.Scalar.Id)],
        static c =>
        {
            var v = c.Read<Vector2>(0);
            c.Write(1, v.X);
            c.Write(2, v.Y);
        },
        "{p1} = {p0}.x; {p2} = {p0}.y;");

    /// <summary>Builds a vector from three scalars.</summary>
    public static ShaderNode Combine3 { get; } = Define(0x233, "Combine",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "x", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "y", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Input(ShaderGraphNodes.CKey, "z", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Vector3Type.Id)],
        static c => c.Write(3, new Vector3(c.Read<float>(0), c.Read<float>(1), c.Read<float>(2))),
        "{p3} = float3({p0}, {p1}, {p2});");

    /// <summary>Trilinear value noise in [0, 1) over a 3D point, with an integer hash so both paths agree exactly.</summary>
    public static ShaderNode Noise3 { get; } = Define(0x234, "Value noise",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "p", ShaderGraphNodes.Vector3Type.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(1, ValueNoise(c.Read<Vector3>(0))),
        "{p1} = valueNoise3({p0});");

    /// <summary>Seconds the renderer has run, supplied by the host for each evaluated sample; animates surfaces and vertices.</summary>
    public static ShaderNode Time { get; } = Define(0x213, "Time",
        [PortDeclaration.Output(ShaderGraphNodes.OutKey, "seconds", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(0, c.Evaluation.Get<SurfaceSample>().Time),
        "{p0} = time;", ShaderStages.None, typeof(SurfaceSample));

    /// <summary>The scene's depth under the decal, supplied by the decal pass for each pixel; zero near, one far.</summary>
    public static ShaderNode SceneDepth { get; } = Define(0x214, "Scene depth",
        [PortDeclaration.Output(ShaderGraphNodes.OutKey, "depth", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(0, c.Evaluation.Get<SurfaceSample>().SceneDepth),
        "{p0} = sceneDepth;", ShaderStages.Decal, typeof(SurfaceSample));

    /// <summary>The surface point under the decal in its local space, from -0.5 to 0.5 on each axis.</summary>
    public static ShaderNode DecalLocal { get; } = Define(0x215, "Decal position",
        [PortDeclaration.Output(ShaderGraphNodes.OutKey, "local", ShaderGraphNodes.Vector3Type.Id)],
        static c => c.Write(0, c.Evaluation.Get<SurfaceSample>().DecalLocal),
        "{p0} = decalLocal;", ShaderStages.Decal, typeof(SurfaceSample));

    /// <summary>The sine of a scalar, in radians.</summary>
    public static ShaderNode Sine { get; } = Define(0x228, "Sine",
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "value", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        static c => c.Write(1, MathF.Sin(c.Read<float>(0))),
        "{p1} = sin({p0});");

    /// <summary>Every fragment-stage node type, in the order they register.</summary>
    public static IReadOnlyList<ShaderNode> All { get; } =
    [
        Scale, Mix, SurfaceUv, WorldPosition, WorldNormal, Add, Subtract, Multiply, Fract, Floor, Abs, Step,
        Smoothstep, Dot3, Split3, Split2, Combine3, Noise3, Time, Sine, SceneDepth, DecalLocal,
    ];

    /// <summary>
    /// The Hermite ramp of <see cref="Smoothstep"/>. A non-finite ratio, from equal edges, clamps as the shader's
    /// intrinsic does.
    /// </summary>
    internal static float Hermite(float edge0, float edge1, float x)
    {
        var t = (x - edge0) / (edge1 - edge0);
        if (float.IsNaN(t))
        {
            return 0f;
        }

        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    /// <summary>Value noise: integer-lattice hashes blended with a smoothstep fade, the same arithmetic as valueNoise3.</summary>
    internal static float ValueNoise(Vector3 p)
    {
        var fx = MathF.Floor(p.X);
        var fy = MathF.Floor(p.Y);
        var fz = MathF.Floor(p.Z);
        var x = (int)fx;
        var y = (int)fy;
        var z = (int)fz;
        var u = Fade(p.X - fx);
        var v = Fade(p.Y - fy);
        var w = Fade(p.Z - fz);

        var x00 = Lerp(Lattice(x, y, z), Lattice(x + 1, y, z), u);
        var x10 = Lerp(Lattice(x, y + 1, z), Lattice(x + 1, y + 1, z), u);
        var x01 = Lerp(Lattice(x, y, z + 1), Lattice(x + 1, y, z + 1), u);
        var x11 = Lerp(Lattice(x, y + 1, z + 1), Lattice(x + 1, y + 1, z + 1), u);
        return Lerp(Lerp(x00, x10, v), Lerp(x01, x11, v), w);
    }

    static float Fade(float t) => t * t * (3f - (2f * t));

    static float Lerp(float a, float b, float t) => a + ((b - a) * t);

    static float Lattice(int x, int y, int z)
    {
        var h = unchecked((uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 1274126177u);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFFFu) / 16777216f;
    }

    static ShaderNode Scalar1(int id, string name, string slang, Func<float, float> apply) => Define(id, name,
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "x", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        c => c.Write(1, apply(c.Read<float>(0))),
        slang);

    static ShaderNode Scalar2(int id, string name, string slang, Func<float, float, float> apply) => Define(id, name,
        [PortDeclaration.Input(ShaderGraphNodes.AKey, "a", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Input(ShaderGraphNodes.BKey, "b", ShaderGraphNodes.Scalar.Id),
            PortDeclaration.Output(ShaderGraphNodes.OutKey, "out", ShaderGraphNodes.Scalar.Id)],
        c => c.Write(2, apply(c.Read<float>(0), c.Read<float>(1))),
        slang);

    static ShaderNode Define(
        int id,
        string name,
        IReadOnlyList<PortDeclaration> ports,
        DataflowEvaluator evaluate,
        string slang,
        ShaderStages stages = ShaderStages.None,
        params Type[] features) =>
        new(new NodeType(ShaderGraphNodes.Id(id), name, ports), new DataflowNode(evaluate, false, features), slang,
            stages);
}
