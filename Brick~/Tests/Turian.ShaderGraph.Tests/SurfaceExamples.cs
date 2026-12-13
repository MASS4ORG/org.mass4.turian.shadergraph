namespace Turian.ShaderGraph.Tests;

/// <summary>
/// The fragment-stage example graphs, authored in code. Each one builds a surface from the sample's position, normal or
/// texture coordinates, so the interpreter and the generated shader can be compared on the same points.
/// </summary>
internal static class SurfaceExamples
{
    /// <summary>Every example by name, each built into the given registry.</summary>
    public static IReadOnlyDictionary<string, Func<GraphTypeRegistry, GraphAsset>> All { get; } =
        new Dictionary<string, Func<GraphTypeRegistry, GraphAsset>>
        {
            ["toon"] = Toon,
            ["dissolve"] = Dissolve,
            ["triplanar-rock"] = Rock,
            ["height-blend-terrain"] = HeightBlend,
            ["snow-surface"] = Snow,
            ["procedural-brick"] = Brick,
            ["wind-sway"] = WindSway,
            ["animated-lava"] = Lava,
        };

    /// <summary>The decal examples by name. They read the decal position, so they are drawn as decals, not surfaces.</summary>
    public static IReadOnlyDictionary<string, Func<GraphTypeRegistry, GraphAsset>> Decals { get; } =
        new Dictionary<string, Func<GraphTypeRegistry, GraphAsset>>
        {
            ["decal-tint"] = DecalTint,
        };

    /// <summary>
    /// A tinted decal whose opacity grows with the distance from the box's centre plane, so the blend depends on where the
    /// decal's box reconstructs the scene.
    /// </summary>
    static GraphAsset DecalTint(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var tint = a.Input("tint", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(1f, 0.2f, 0.1f));
        var local = a.Add(SurfaceNodes.Split3.Type);
        a.Connect(Source(a, SurfaceNodes.DecalLocal), local.Port(ShaderGraphNodes.AKey));
        var opacity = Add(a, Unary(a, SurfaceNodes.Abs, local.Port(ShaderGraphNodes.ZKey)),
            Constant(a, "half", 0.5f));

        a.Output("albedo", ShaderGraphNodes.Colour.Id, tint);
        a.Output("opacity", ShaderGraphNodes.Scalar.Id, opacity);
        return a.Build();
    }

    /// <summary>Diffuse is quantized into three bands; the albedo switches between two colours by the normal's facing.</summary>
    static GraphAsset Toon(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var lit = a.Input("lit", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.95f, 0.6f, 0.3f));
        var shade = a.Input("shade", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.35f, 0.2f, 0.45f));
        var up = a.Input("up", ShaderGraphNodes.Vector3Type.Id, new Vector3(0f, 1f, 0f));
        var threshold = a.Input("threshold", ShaderGraphNodes.Scalar.Id, 0.5f);
        var bands = a.Input("bands", ShaderGraphNodes.Scalar.Id, 3f);

        var facing = a.Add(SurfaceNodes.Dot3.Type);
        a.Connect(Normal(a), facing.Port(ShaderGraphNodes.AKey));
        a.Connect(up, facing.Port(ShaderGraphNodes.BKey));

        var step = a.Add(SurfaceNodes.Step.Type);
        a.Connect(threshold, step.Port(ShaderGraphNodes.AKey));
        a.Connect(facing.Port(ShaderGraphNodes.OutKey), step.Port(ShaderGraphNodes.BKey));

        var mix = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(shade, mix.Port(ShaderGraphNodes.AKey));
        a.Connect(lit, mix.Port(ShaderGraphNodes.BKey));
        a.Connect(step.Port(ShaderGraphNodes.OutKey), mix.Port(ShaderGraphNodes.FactorKey));

        WriteSurface(a, mix.Port(ShaderGraphNodes.OutKey), roughness: 0.8f);
        a.Output("shadingSteps", ShaderGraphNodes.Scalar.Id, bands);
        return a.Build();
    }

    /// <summary>
    /// Cut-out dissolve on value noise over the surface position, with a glowing edge band. The alphaCutoff output
    /// selects the Mask alpha mode, so the cut-out discards pixels.
    /// </summary>
    static GraphAsset Dissolve(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var threshold = a.Input("threshold", ShaderGraphNodes.Scalar.Id, 0.45f);
        var edgeWidth = a.Input("edgeWidth", ShaderGraphNodes.Scalar.Id, 0.06f);
        var ember = a.Input("ember", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(1f, 0.45f, 0.1f));
        var grey = a.Input("grey", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.4f, 0.4f, 0.42f));

        var noise = a.Add(SurfaceNodes.Noise3.Type);
        a.Connect(Position(a), noise.Port(ShaderGraphNodes.AKey));

        var keep = a.Add(SurfaceNodes.Step.Type);
        a.Connect(threshold, keep.Port(ShaderGraphNodes.AKey));
        a.Connect(noise.Port(ShaderGraphNodes.OutKey), keep.Port(ShaderGraphNodes.BKey));

        var edgeEnd = a.Add(SurfaceNodes.Add.Type);
        a.Connect(threshold, edgeEnd.Port(ShaderGraphNodes.AKey));
        a.Connect(edgeWidth, edgeEnd.Port(ShaderGraphNodes.BKey));

        var past = a.Add(SurfaceNodes.Step.Type);
        a.Connect(edgeEnd.Port(ShaderGraphNodes.OutKey), past.Port(ShaderGraphNodes.AKey));
        a.Connect(noise.Port(ShaderGraphNodes.OutKey), past.Port(ShaderGraphNodes.BKey));

        var band = a.Add(SurfaceNodes.Subtract.Type);
        a.Connect(keep.Port(ShaderGraphNodes.OutKey), band.Port(ShaderGraphNodes.AKey));
        a.Connect(past.Port(ShaderGraphNodes.OutKey), band.Port(ShaderGraphNodes.BKey));

        var glow = a.Add(SurfaceNodes.Scale.Type);
        a.Connect(ember, glow.Port(ShaderGraphNodes.AKey));
        a.Connect(band.Port(ShaderGraphNodes.OutKey), glow.Port(ShaderGraphNodes.BKey));

        a.Output("albedo", ShaderGraphNodes.Colour.Id, grey);
        a.Output("opacity", ShaderGraphNodes.Scalar.Id, keep.Port(ShaderGraphNodes.OutKey));
        a.Output("roughness", ShaderGraphNodes.Scalar.Id, Constant(a, "roughness", 0.8f));
        a.Output("emissive", ShaderGraphNodes.Colour.Id, glow.Port(ShaderGraphNodes.OutKey));
        a.Output("alphaCutoff", ShaderGraphNodes.Scalar.Id, Constant(a, "alphaCutoff", 0.5f));
        return a.Build();
    }

    /// <summary>A rock built from solid 3D value noise over the position, so it has no seams and needs no UV.</summary>
    static GraphAsset Rock(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var dark = a.Input("dark", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.22f, 0.2f, 0.19f));
        var light = a.Input("light", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.6f, 0.56f, 0.5f));

        var noise = a.Add(SurfaceNodes.Noise3.Type);
        a.Connect(Position(a), noise.Port(ShaderGraphNodes.AKey));

        var mix = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(dark, mix.Port(ShaderGraphNodes.AKey));
        a.Connect(light, mix.Port(ShaderGraphNodes.BKey));
        a.Connect(noise.Port(ShaderGraphNodes.OutKey), mix.Port(ShaderGraphNodes.FactorKey));

        WriteSurface(a, mix.Port(ShaderGraphNodes.OutKey), roughness: 0.9f);
        return a.Build();
    }

    /// <summary>Grass below a height band and rock above it, blended by a smoothstep on the world height.</summary>
    static GraphAsset HeightBlend(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var grass = a.Input("grass", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.28f, 0.45f, 0.18f));
        var rock = a.Input("rock", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.45f, 0.42f, 0.4f));
        var low = a.Input("low", ShaderGraphNodes.Scalar.Id, 0.5f);
        var high = a.Input("high", ShaderGraphNodes.Scalar.Id, 1.5f);

        var split = a.Add(SurfaceNodes.Split3.Type);
        a.Connect(Position(a), split.Port(ShaderGraphNodes.AKey));

        var blend = a.Add(SurfaceNodes.Smoothstep.Type);
        a.Connect(low, blend.Port(ShaderGraphNodes.AKey));
        a.Connect(high, blend.Port(ShaderGraphNodes.BKey));
        a.Connect(split.Port(ShaderGraphNodes.YKey), blend.Port(ShaderGraphNodes.CKey));

        var mix = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(grass, mix.Port(ShaderGraphNodes.AKey));
        a.Connect(rock, mix.Port(ShaderGraphNodes.BKey));
        a.Connect(blend.Port(ShaderGraphNodes.OutKey), mix.Port(ShaderGraphNodes.FactorKey));

        WriteSurface(a, mix.Port(ShaderGraphNodes.OutKey), roughness: 0.9f);
        return a.Build();
    }

    /// <summary>White where the normal faces up, with a smoothstep mask that also lowers roughness.</summary>
    static GraphAsset Snow(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var up = a.Input("up", ShaderGraphNodes.Vector3Type.Id, new Vector3(0f, 1f, 0f));
        var rock = a.Input("rock", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.4f, 0.38f, 0.36f));
        var snow = a.Input("snow", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.95f, 0.96f, 1f));
        var low = a.Input("low", ShaderGraphNodes.Scalar.Id, 0.5f);
        var high = a.Input("high", ShaderGraphNodes.Scalar.Id, 0.8f);
        var baseRoughness = a.Input("baseRoughness", ShaderGraphNodes.Scalar.Id, 0.9f);
        var reduction = a.Input("reduction", ShaderGraphNodes.Scalar.Id, 0.5f);

        var facing = a.Add(SurfaceNodes.Dot3.Type);
        a.Connect(Normal(a), facing.Port(ShaderGraphNodes.AKey));
        a.Connect(up, facing.Port(ShaderGraphNodes.BKey));

        var mask = a.Add(SurfaceNodes.Smoothstep.Type);
        a.Connect(low, mask.Port(ShaderGraphNodes.AKey));
        a.Connect(high, mask.Port(ShaderGraphNodes.BKey));
        a.Connect(facing.Port(ShaderGraphNodes.OutKey), mask.Port(ShaderGraphNodes.CKey));

        var mix = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(rock, mix.Port(ShaderGraphNodes.AKey));
        a.Connect(snow, mix.Port(ShaderGraphNodes.BKey));
        a.Connect(mask.Port(ShaderGraphNodes.OutKey), mix.Port(ShaderGraphNodes.FactorKey));

        var lowered = a.Add(SurfaceNodes.Multiply.Type);
        a.Connect(mask.Port(ShaderGraphNodes.OutKey), lowered.Port(ShaderGraphNodes.AKey));
        a.Connect(reduction, lowered.Port(ShaderGraphNodes.BKey));

        var roughness = a.Add(SurfaceNodes.Subtract.Type);
        a.Connect(baseRoughness, roughness.Port(ShaderGraphNodes.AKey));
        a.Connect(lowered.Port(ShaderGraphNodes.OutKey), roughness.Port(ShaderGraphNodes.BKey));

        WriteSurface(a, mix.Port(ShaderGraphNodes.OutKey), roughness: null);
        a.Output("roughness", ShaderGraphNodes.Scalar.Id, roughness.Port(ShaderGraphNodes.OutKey));
        return a.Build();
    }

    /// <summary>Running-bond brick over the surface UVs, with mortar lines where either fraction is near an edge.</summary>
    static GraphAsset Brick(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var brick = a.Input("brick", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.62f, 0.28f, 0.2f));
        var mortar = a.Input("mortar", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.78f, 0.76f, 0.72f));
        var columns = Constant(a, "columns", 4f);
        var rows = Constant(a, "rows", 8f);
        var half = Constant(a, "half", 0.5f);
        var width = Constant(a, "mortarWidth", 0.08f);

        var split = a.Add(SurfaceNodes.Split2.Type);
        a.Connect(Uv(a), split.Port(ShaderGraphNodes.AKey));

        var u = Multiply(a, split.Port(ShaderGraphNodes.XKey), columns);
        var v = Multiply(a, split.Port(ShaderGraphNodes.YKey), rows);

        var row = a.Add(SurfaceNodes.Floor.Type);
        a.Connect(v, row.Port(ShaderGraphNodes.AKey));
        var stagger = Multiply(a, Multiply(a, row.Port(ShaderGraphNodes.OutKey), half), half);
        var shifted = a.Add(SurfaceNodes.Add.Type);
        a.Connect(u, shifted.Port(ShaderGraphNodes.AKey));
        a.Connect(stagger, shifted.Port(ShaderGraphNodes.BKey));

        var fu = Fract(a, shifted.Port(ShaderGraphNodes.OutKey));
        var fv = Fract(a, v);
        var inColumn = Step(a, width, fu);
        var inRow = Step(a, width, fv);
        var inside = Multiply(a, inColumn, inRow);

        var mix = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(mortar, mix.Port(ShaderGraphNodes.AKey));
        a.Connect(brick, mix.Port(ShaderGraphNodes.BKey));
        a.Connect(inside, mix.Port(ShaderGraphNodes.FactorKey));

        WriteSurface(a, mix.Port(ShaderGraphNodes.OutKey), roughness: 0.85f);
        return a.Build();
    }

    /// <summary>Writes the albedo, a dielectric metallic value, the roughness and black emission.</summary>
    static void WriteSurface(GraphAuthor a, ElementId albedo, float? roughness)
    {
        a.Output("albedo", ShaderGraphNodes.Colour.Id, albedo);
        a.Output("metallic", ShaderGraphNodes.Scalar.Id, Constant(a, "metallic", 0f));
        if (roughness is { } value)
        {
            a.Output("roughness", ShaderGraphNodes.Scalar.Id, Constant(a, "roughness", value));
        }

        a.Output("emissive", ShaderGraphNodes.Colour.Id, a.Input("black", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0f, 0f, 0f)));
    }

    /// <summary>
    /// A sway: the vertex offset pushes each vertex along x by a sine of time and world x, weighted by height. The leaves
    /// lighten with the same wave, so the surface reads the time too.
    /// </summary>
    static GraphAsset WindSway(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var amplitude = a.Input("amplitude", ShaderGraphNodes.Scalar.Id, 0.2f);
        var speed = a.Input("speed", ShaderGraphNodes.Scalar.Id, 2f);
        var frequency = a.Input("frequency", ShaderGraphNodes.Scalar.Id, 1.5f);
        var leaf = a.Input("leaf", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.2f, 0.55f, 0.22f));
        var pale = a.Input("pale", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.7f, 0.85f, 0.4f));

        var parts = a.Add(SurfaceNodes.Split3.Type);
        a.Connect(Position(a), parts.Port(ShaderGraphNodes.AKey));
        var phase = Add(a, Multiply(a, Source(a, SurfaceNodes.Time), speed),
            Multiply(a, parts.Port(ShaderGraphNodes.XKey), frequency));
        var sine = a.Add(SurfaceNodes.Sine.Type);
        a.Connect(phase, sine.Port(ShaderGraphNodes.AKey));
        var wave = sine.Port(ShaderGraphNodes.OutKey);

        var sway = Multiply(a, Multiply(a, wave, amplitude), Unary(a, SurfaceNodes.Abs, parts.Port(ShaderGraphNodes.YKey)));
        var offset = a.Add(SurfaceNodes.Combine3.Type);
        a.Connect(sway, offset.Port(ShaderGraphNodes.AKey));
        a.Connect(Constant(a, "zero", 0f), offset.Port(ShaderGraphNodes.BKey));
        a.Connect(Constant(a, "zero", 0f), offset.Port(ShaderGraphNodes.CKey));
        a.Output(VertexShaderGenerator.OffsetOutput, ShaderGraphNodes.Vector3Type.Id, offset.Port(ShaderGraphNodes.OutKey));

        var mix = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(leaf, mix.Port(ShaderGraphNodes.AKey));
        a.Connect(pale, mix.Port(ShaderGraphNodes.BKey));
        a.Connect(Unary(a, SurfaceNodes.Abs, wave), mix.Port(ShaderGraphNodes.FactorKey));
        WriteSurface(a, mix.Port(ShaderGraphNodes.OutKey), roughness: 0.7f);
        return a.Build();
    }

    /// <summary>
    /// Animated lava: value noise over the scaled UV and time blends two colours. The blend is the emissive glow, and the
    /// glow's strength also sets the albedo, so the surface moves through both outputs.
    /// </summary>
    static GraphAsset Lava(GraphTypeRegistry registry)
    {
        var a = new GraphAuthor(registry);
        var hot = a.Input("hot", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(1f, 0.35f, 0.05f));
        var cool = a.Input("cool", ShaderGraphNodes.Colour.Id, GraphAuthor.Rgb(0.12f, 0.02f, 0.01f));
        var scale = a.Input("scale", ShaderGraphNodes.Scalar.Id, 3f);
        var speed = a.Input("speed", ShaderGraphNodes.Scalar.Id, 0.4f);
        var strength = a.Input("strength", ShaderGraphNodes.Scalar.Id, 1.6f);

        var uv = a.Add(SurfaceNodes.Split2.Type);
        a.Connect(Uv(a), uv.Port(ShaderGraphNodes.AKey));
        var field = a.Add(SurfaceNodes.Combine3.Type);
        a.Connect(Multiply(a, uv.Port(ShaderGraphNodes.XKey), scale), field.Port(ShaderGraphNodes.AKey));
        a.Connect(Multiply(a, uv.Port(ShaderGraphNodes.YKey), scale), field.Port(ShaderGraphNodes.BKey));
        a.Connect(Multiply(a, Source(a, SurfaceNodes.Time), speed), field.Port(ShaderGraphNodes.CKey));

        var noise = a.Add(SurfaceNodes.Noise3.Type);
        a.Connect(field.Port(ShaderGraphNodes.OutKey), noise.Port(ShaderGraphNodes.AKey));

        var blend = a.Add(SurfaceNodes.Mix.Type);
        a.Connect(cool, blend.Port(ShaderGraphNodes.AKey));
        a.Connect(hot, blend.Port(ShaderGraphNodes.BKey));
        a.Connect(noise.Port(ShaderGraphNodes.OutKey), blend.Port(ShaderGraphNodes.FactorKey));
        var lava = blend.Port(ShaderGraphNodes.OutKey);

        var glow = a.Add(SurfaceNodes.Scale.Type);
        a.Connect(lava, glow.Port(ShaderGraphNodes.AKey));
        a.Connect(strength, glow.Port(ShaderGraphNodes.BKey));

        var quarter = Constant(a, "quarter", 0.25f);
        a.Output("albedo", ShaderGraphNodes.Colour.Id, Scale(a, lava, Multiply(a, strength, quarter)));
        a.Output("metallic", ShaderGraphNodes.Scalar.Id, Constant(a, "metallic", 0f));
        a.Output("roughness", ShaderGraphNodes.Scalar.Id, Constant(a, "roughness", 0.9f));
        a.Output("emissive", ShaderGraphNodes.Colour.Id, glow.Port(ShaderGraphNodes.OutKey));
        return a.Build();
    }

    static ElementId Scale(GraphAuthor a, ElementId colour, ElementId factor)
    {
        var node = a.Add(SurfaceNodes.Scale.Type);
        a.Connect(colour, node.Port(ShaderGraphNodes.AKey));
        a.Connect(factor, node.Port(ShaderGraphNodes.BKey));
        return node.Port(ShaderGraphNodes.OutKey);
    }

    static ElementId Add(GraphAuthor a, ElementId x, ElementId y)
    {
        var node = a.Add(SurfaceNodes.Add.Type);
        a.Connect(x, node.Port(ShaderGraphNodes.AKey));
        a.Connect(y, node.Port(ShaderGraphNodes.BKey));
        return node.Port(ShaderGraphNodes.OutKey);
    }

    static ElementId Unary(GraphAuthor a, ShaderNode node, ElementId x)
    {
        var added = a.Add(node.Type);
        a.Connect(x, added.Port(ShaderGraphNodes.AKey));
        return added.Port(ShaderGraphNodes.OutKey);
    }

    static ElementId Constant(GraphAuthor a, string name, float value) =>
        a.Input(name, ShaderGraphNodes.Scalar.Id, value);

    static ElementId Multiply(GraphAuthor a, ElementId x, ElementId y)
    {
        var node = a.Add(SurfaceNodes.Multiply.Type);
        a.Connect(x, node.Port(ShaderGraphNodes.AKey));
        a.Connect(y, node.Port(ShaderGraphNodes.BKey));
        return node.Port(ShaderGraphNodes.OutKey);
    }

    static ElementId Fract(GraphAuthor a, ElementId x)
    {
        var node = a.Add(SurfaceNodes.Fract.Type);
        a.Connect(x, node.Port(ShaderGraphNodes.AKey));
        return node.Port(ShaderGraphNodes.OutKey);
    }

    static ElementId Step(GraphAuthor a, ElementId edge, ElementId x)
    {
        var node = a.Add(SurfaceNodes.Step.Type);
        a.Connect(edge, node.Port(ShaderGraphNodes.AKey));
        a.Connect(x, node.Port(ShaderGraphNodes.BKey));
        return node.Port(ShaderGraphNodes.OutKey);
    }

    static ElementId Position(GraphAuthor a) => Source(a, SurfaceNodes.WorldPosition);

    static ElementId Normal(GraphAuthor a) => Source(a, SurfaceNodes.WorldNormal);

    static ElementId Uv(GraphAuthor a) => Source(a, SurfaceNodes.SurfaceUv);

    static ElementId Source(GraphAuthor a, ShaderNode node) => a.Add(node.Type).Port(ShaderGraphNodes.OutKey);
}
