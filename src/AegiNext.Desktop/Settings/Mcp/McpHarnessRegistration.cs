using System.Security.Cryptography;
using System.Text;
using AegiNext.Desktop.Automation;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Settings.Mcp;

internal sealed class McpHarnessRegistration(McpDesktopAutomation automation, McpProfile profile)
{
    internal async Task<McpServiceStatus> RegisterAsync(McpHarnessInstallation installation, McpPreferences settings, CancellationToken token)
    {
        if (!installation.Installed)
        {
            throw new McpOperationException("client_not_installed", "The MCP client was not found on this computer.");
        }
        profile.EnsurePrivateDirectory();
        await using var lease = AcquireLease(installation);
        var original = await McpHarnessConfiguration.ReadBytesAsync(installation.ConfigPath, token).ConfigureAwait(false);
        if (installation.Kind is McpHarnessKind.DEEPSEEK_DESKTOP or McpHarnessKind.DEEPSEEK_WEB)
        {
            var home = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(installation.ConfigPath)!, "..", "..", "cordis.patch.yml"));
            if (await McpHarnessConfiguration.ReadBytesAsync(home, token).ConfigureAwait(false) is { } bytes)
            {
                McpHarnessConfiguration.CheckDeepSeekConflict(Encoding.UTF8.GetString(bytes));
            }
        }
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var bearer = installation.Id + "." + secret;
        var next = McpHarnessConfiguration.Change(installation, original, settings.Endpoint, bearer);
        await VerifyUnchangedAsync(installation.ConfigPath, original, token).ConfigureAwait(false);
        await McpSettingsFile.WritePrivateFileAsync(installation.ConfigPath, next, token).ConfigureAwait(false);
        try
        {
            return await automation.RegisterClientAsync(new(installation.Id, bearer, settings.Port), CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch
        {
            await VerifyUnchangedAsync(installation.ConfigPath, next, CancellationToken.None).ConfigureAwait(false);
            if (original is null)
            {
                File.Delete(installation.ConfigPath);
            }
            else
            {
                await McpSettingsFile.WritePrivateFileAsync(installation.ConfigPath, original, CancellationToken.None).ConfigureAwait(false);
            }
            throw;
        }
    }

    internal async Task<McpServiceStatus> RevokeAsync(McpHarnessInstallation installation, CancellationToken token)
    {
        profile.EnsurePrivateDirectory();
        await using var lease = AcquireLease(installation);
        var status = await automation.RevokeClientAsync(installation.Id, token).ConfigureAwait(false);
        if (await McpHarnessConfiguration.ReadBytesAsync(installation.ConfigPath, token).ConfigureAwait(false) is { } original)
        {
            var next = McpHarnessConfiguration.Change(installation, original, null, null);
            if (!original.AsSpan().SequenceEqual(next))
            {
                await VerifyUnchangedAsync(installation.ConfigPath, original, token).ConfigureAwait(false);
                await McpSettingsFile.WritePrivateFileAsync(installation.ConfigPath, next, token).ConfigureAwait(false);
            }
        }
        return status;
    }

    private FileStream AcquireLease(McpHarnessInstallation installation)
    {
        try
        {
            return new(Path.Combine(profile.DirectoryPath, installation.Id + ".lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw new McpOperationException("config_busy", "Another AegiNext window is updating that MCP client.");
        }
    }

    private static async Task VerifyUnchangedAsync(string path, byte[]? previous, CancellationToken token)
    {
        var current = await McpHarnessConfiguration.ReadBytesAsync(path, token).ConfigureAwait(false);
        if (current is null != (previous is null) || current is not null && !current.AsSpan().SequenceEqual(previous))
        {
            throw new McpOperationException("config_changed", "The MCP client configuration changed. Refresh and retry.");
        }
    }
}
