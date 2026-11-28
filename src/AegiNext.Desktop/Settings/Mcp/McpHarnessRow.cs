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
        var (skillTextKey, skillIconKey) = installation.SkillState switch
        {
            McpHarnessSkillState.INSTALLED => ("Settings.McpSkillInstalledLabel", "Check"),
            McpHarnessSkillState.UPDATE_AVAILABLE => ("Settings.McpUpdateSkill", "Refresh"),
            _ => ("Settings.McpInstallSkill", "Download")
        };
        SkillText = Localization.Get(skillTextKey);
        SkillIconKey = skillIconKey;
        Register = register;
        Revoke = revoke;
        InstallSkill = installSkill;
    }

    internal McpHarnessInstallation Installation { get; }
    internal bool CanInstallSkill => Installation.Installed && Installation.SkillState != McpHarnessSkillState.INSTALLED;
    public string Name => Installation.Name;
    public string Status { get; }
    public bool CanRegister => Installation.Installed;
    public bool CanRevoke { get; }
    public string RegisterText { get; }
    public string RegisterIconKey => CanRevoke ? "Refresh" : "AddLink";
    public string SkillText { get; }
    public string SkillIconKey { get; }
    public ICommand Register { get; }
    public ICommand Revoke { get; }
    public ICommand InstallSkill { get; }
}
