using AegiNext.Desktop.I18n;
using AegiNext.Mcp.Protocol;
using System.Windows.Input;

namespace AegiNext.Desktop.Settings.Mcp;

public sealed class McpHarnessRow
{
    internal McpHarnessRow(McpHarnessInstallation installation, McpRegisteredClient? entry, int port,
        ICommand register, ICommand revoke, ICommand installSkill)
    {
        Installation = installation;
        CanRevoke = entry is not null;
        Status = Localization.Get(entry is null
            ? installation.Installed ? "Settings.McpInstalled" : "Settings.McpNotInstalled"
            : entry.Port != port ? "Settings.McpNeedsUpdate" : entry.HasConnected ? "Settings.McpConnected" : "Settings.McpRegistered");
        RegisterText = Localization.Get(CanRevoke ? "Settings.McpUpdateRegistration" : "Settings.McpRegister");
        Register = register;
        Revoke = revoke;
        InstallSkill = installSkill;
    }

    internal McpHarnessInstallation Installation { get; }
    public string Name => Installation.Name;
    public string Status { get; }
    public bool CanRegister => Installation.Installed;
    public bool CanRevoke { get; }
    public string RegisterText { get; }
    public string RegisterIconKey => CanRevoke ? "Refresh" : "AddLink";
    public ICommand Register { get; }
    public ICommand Revoke { get; }
    public ICommand InstallSkill { get; }
}
