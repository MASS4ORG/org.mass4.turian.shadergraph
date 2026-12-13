using Gaya.Sdk;
using Microsoft.Extensions.DependencyInjection;

namespace Turian.Editor.ShaderGraph;

/// <summary>
/// Adds shader graphs to the running studio while the brick's editor code is loaded: the Create menu entry, the bake
/// that runs when a graph is saved and the Blackboard panel.
/// </summary>
public sealed class ShaderGraphLivePlugin : ILivePlugin
{
    /// <inheritdoc />
    public IDisposable Activate(LivePluginContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var withdrawals = new Withdrawals();
        try
        {
            var host = GraphEditorHost.From(context.Services);
            withdrawals.Add(GraphTypeModules.Add(new ShaderGraphNodes()).Dispose);
            withdrawals.Add(context.Services.GetRequiredService<AssetCreationCatalog>()
                .Add(new ShaderGraphCreation(host)).Dispose);
            withdrawals.Add(GraphSaveHooks.Add(new ShaderGraphBakeHook(host)).Dispose);
            withdrawals.Add(GraphViewDecorators.Add(new ShaderGraphViewDecorator()).Dispose);
            context.Panels.Register(PanelDescriptor.ForDocuments(ShaderGraphBlackboardPanel.PanelId, "Blackboard",
                PanelPlacement.Left, [GraphDocumentKind.KindId], static (services, document) =>
                    new ShaderGraphBlackboardPanel(services.GetRequiredService<AssetWorkspace>(), document.Id)));
            withdrawals.Add(() => context.Panels.Remove(ShaderGraphBlackboardPanel.PanelId));
            context.Panels.Register(PanelDescriptor.ForDocuments(ShaderGraphPreviewPanel.PanelId, "Preview",
                PanelPlacement.Right, [GraphDocumentKind.KindId], static (services, document) =>
                    new ShaderGraphPreviewPanel(services.GetRequiredService<AssetWorkspace>(), document.Id, services)));
            withdrawals.Add(() => context.Panels.Remove(ShaderGraphPreviewPanel.PanelId));
        }
        catch
        {
            withdrawals.Dispose();
            throw;
        }

        return withdrawals;
    }

    // Withdraws the newest contribution first.
    sealed class Withdrawals : IDisposable
    {
        readonly Stack<Action> actions = new();

        public void Add(Action withdraw) => actions.Push(withdraw);

        public void Dispose()
        {
            while (actions.TryPop(out var withdraw))
            {
                withdraw();
            }
        }
    }
}
