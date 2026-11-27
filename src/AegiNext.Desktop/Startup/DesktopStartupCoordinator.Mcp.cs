using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Startup;

internal sealed partial class DesktopStartupCoordinator
{
    private EffectLibraryRevisionMonitor? effectLibraryRevisionMonitor;

    private void StartMcpAutomation()
    {
        var automation = new McpDesktopAutomation(this, new McpProfile(context.PreferencesStore.DirectoryPath));
        context.McpAutomation = automation;
        ActivateProjectInOtherInstanceAsync = automation.ActivateOtherInstanceAsync;
        effectLibraryRevisionMonitor = new(context);
    }

    private async ValueTask DisposeMcpAutomationAsync()
    {
        effectLibraryRevisionMonitor?.Dispose();
        effectLibraryRevisionMonitor = null;
        ActivateProjectInOtherInstanceAsync = null;
        if (context.McpAutomation is { } automation)
        {
            context.McpAutomation = null;
            await automation.DisposeAsync();
        }
    }
}
