namespace AegiNext.Desktop.Settings.Mcp;

internal static class McpHarnessDiscovery
{
    internal static IReadOnlyList<McpHarnessInstallation> Read()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var codex = Path.Combine(ConfigHome("CODEX_HOME", home, ".codex"), "config.toml");
        var claude = Path.Combine(ConfigHome("CLAUDE_CONFIG_DIR", home, string.Empty), ".claude.json");
        var dsh = ConfigHome("DSH_HOME", home, ".dsh");
        var desktop = Path.Combine(dsh, "profiles", "desktop");
        var web = Path.Combine(dsh, "profiles", "web");
        var hasDsh = ExistsOnPath("dsh", home);
        return
        [
            new(McpHarnessKind.CODEX, "codex", "ChatGPT / Codex", codex,
                ExistsOnPath("codex", home) || ExistsApplication("ChatGPT", home, local) || ExistsApplication("Codex", home, local)),
            new(McpHarnessKind.CLAUDE_CODE, "claude", "Claude Code", claude, ExistsOnPath("claude", home)),
            new(McpHarnessKind.DEEPSEEK_DESKTOP, "dsh-desktop", "DeepSeek Harness Desktop", Path.Combine(desktop, "cordis.patch.yml"),
                ExistsApplication("DeepSeek Harness", home, local) || File.Exists(Path.Combine(desktop, "package.json"))),
            new(McpHarnessKind.DEEPSEEK_WEB, "dsh-web", "DeepSeek Harness CLI / Web", Path.Combine(web, "cordis.patch.yml"), hasDsh)
        ];
    }

    private static string ConfigHome(string variable, string home, string defaultDirectory)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        return !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) ? Path.GetFullPath(value) : Path.Combine(home, defaultDirectory);
    }

    private static bool ExistsApplication(string name, string home, string local)
    {
        if (OperatingSystem.IsMacOS())
        {
            return Directory.Exists(Path.Combine("/Applications", name + ".app")) ||
                   Directory.Exists(Path.Combine(home, "Applications", name + ".app"));
        }
        return OperatingSystem.IsWindows() &&
               (File.Exists(Path.Combine(local, "Microsoft", "WindowsApps", name + ".exe")) ||
                File.Exists(Path.Combine(local, "Programs", name, name + ".exe")) ||
                File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), name, name + ".exe")));
    }

    private static bool ExistsOnPath(string name, string home)
    {
        var path = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        string[] roots = OperatingSystem.IsWindows()
            ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"), Path.Combine(home, ".local", "bin")]
            : ["/opt/homebrew/bin", "/usr/local/bin", Path.Combine(home, ".local", "bin"), Path.Combine(home, ".npm-global", "bin"), Path.Combine(home, ".volta", "bin")];
        string[] suffixes = OperatingSystem.IsWindows() ? [".exe", ".cmd"] : [string.Empty];
        return path.Concat(roots).Where(Path.IsPathFullyQualified).Any(directory =>
            suffixes.Any(suffix => File.Exists(Path.Combine(directory, name + suffix))));
    }
}
