namespace AegiNext.Desktop.Settings.Mcp;

internal static class McpHarnessDiscovery
{
    internal static IReadOnlyList<McpHarnessInstallation> Read() => Read(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetEnvironmentVariable);

    internal static IReadOnlyList<McpHarnessInstallation> Read(string home, string local, Func<string, string?> readEnvironment)
    {
        var path = readEnvironment("PATH");
        var codex = Path.Combine(AbsolutePath(readEnvironment("CODEX_HOME")) ?? Path.Combine(home, ".codex"), "config.toml");
        var claudeHome = AbsolutePath(readEnvironment("CLAUDE_CONFIG_DIR"));
        var claude = Path.Combine(claudeHome ?? home, ".claude.json");
        var dsh = AbsolutePath(readEnvironment("DSH_HOME")) ?? Path.Combine(home, ".dsh");
        var dshSkills = Path.Combine(dsh, "skills");
        var desktop = Path.Combine(dsh, "profiles", "desktop");
        var web = Path.Combine(dsh, "profiles", "web");
        var hasDsh = ExistsOnPath("dsh", home, path);
        return
        [
            new(McpHarnessKind.CODEX, "codex", "ChatGPT / Codex", codex,
                Path.Combine(home, ".agents", "skills"),
                ExistsOnPath("codex", home, path) || ExistsApplication("ChatGPT", home, local) || ExistsApplication("Codex", home, local)),
            new(McpHarnessKind.CLAUDE_CODE, "claude", "Claude Code", claude,
                Path.Combine(claudeHome ?? Path.Combine(home, ".claude"), "skills"), ExistsOnPath("claude", home, path)),
            new(McpHarnessKind.DEEPSEEK_DESKTOP, "dsh-desktop", "DeepSeek Harness Desktop", Path.Combine(desktop, "cordis.patch.yml"), dshSkills,
                ExistsApplication("DeepSeek Harness", home, local) || File.Exists(Path.Combine(desktop, "package.json"))),
            new(McpHarnessKind.DEEPSEEK_WEB, "dsh-web", "DeepSeek Harness CLI / Web", Path.Combine(web, "cordis.patch.yml"), dshSkills, hasDsh)
        ];
    }

    private static string? AbsolutePath(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) ? Path.GetFullPath(value) : null;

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

    private static bool ExistsOnPath(string name, string home, string? searchPath)
    {
        var path = (searchPath ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        string[] roots = OperatingSystem.IsWindows()
            ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"), Path.Combine(home, ".local", "bin")]
            : ["/opt/homebrew/bin", "/usr/local/bin", Path.Combine(home, ".local", "bin"), Path.Combine(home, ".npm-global", "bin"), Path.Combine(home, ".volta", "bin")];
        string[] suffixes = OperatingSystem.IsWindows() ? [".exe", ".cmd"] : [string.Empty];
        return path.Concat(roots).Where(Path.IsPathFullyQualified).Any(directory =>
            suffixes.Any(suffix => File.Exists(Path.Combine(directory, name + suffix))));
    }
}
