using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Startup;

internal sealed partial class DesktopStartupCoordinator
{
    private void StartMcpAutomation()
    {
        var automation = new McpDesktopAutomation(this, new McpProfile(context.PreferencesStore.DirectoryPath));
        context.McpAutomation = automation;
        ActivateProjectInOtherInstanceAsync = automation.ActivateOtherInstanceAsync;
    }

    private async ValueTask DisposeMcpAutomationAsync()
    {
        ActivateProjectInOtherInstanceAsync = null;
        if (context.McpAutomation is { } automation)
        {
            context.McpAutomation = null;
            await automation.DisposeAsync();
        }
    }
}
