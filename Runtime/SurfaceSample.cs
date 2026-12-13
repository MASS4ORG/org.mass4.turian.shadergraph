namespace Turian.Engine.ShaderGraph;

/// <summary>
/// The surface point a graph is evaluated at: texture coordinates, world position and world normal. The host supplies
/// one per evaluation, and the generated fragment shader supplies the same values per pixel.
/// </summary>
/// <param name="Uv">Texture coordinates.</param>
/// <param name="Position">World-space position.</param>
/// <param name="Normal">World-space normal, unit length.</param>
/// <param name="Time">Seconds the renderer has run, read by the time node.</param>
/// <param name="SceneDepth">The resolved scene depth under a decal, 0 near to 1 far, read by the scene depth node.</param>
/// <param name="DecalLocal">The surface point under a decal in its local space, each axis from -0.5 to 0.5.</param>
public sealed record SurfaceSample(
    Vector2 Uv,
    Vector3 Position,
    Vector3 Normal,
    float Time = 0f,
    float SceneDepth = 1f,
    Vector3 DecalLocal = default);
