namespace Turian.Engine.ShaderGraph;

/// <summary>The starting graphs the asset browser's Create menu offers for a shader graph.</summary>
public enum ShaderGraphTemplate
{
    /// <summary>A lit surface: a base colour and a roughness wired to the Fragment node.</summary>
    Lit,

    /// <summary>A decal: a tint whose opacity fades with the distance from the decal's centre plane.</summary>
    Decal,

    /// <summary>An empty Fragment node with its defaults, for building a surface from nothing.</summary>
    Blank,
}
