namespace Turian.Engine.ShaderGraph;

/// <summary>Adds the shader value and node types to the session's graph types.</summary>
public sealed class ShaderGraphModule : IEngineServiceModule
{
    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IGraphTypeModule, ShaderGraphNodes>();
}
