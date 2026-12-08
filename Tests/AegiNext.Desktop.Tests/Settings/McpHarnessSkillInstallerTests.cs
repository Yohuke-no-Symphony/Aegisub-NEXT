using AegiNext.Desktop.Settings.Mcp;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Tests.Settings;

public sealed class McpHarnessSkillInstallerTests : IDisposable
{
    private readonly DirectoryInfo scratch = Directory.CreateTempSubdirectory("aeginext-skill-tests-");

    private string SkillDirectory => Path.Combine(scratch.FullName, "skills");
    private string SkillFolder => Path.Combine(SkillDirectory, "aeginext-mcp");
    private string SkillPath => Path.Combine(SkillFolder, "SKILL.md");

    [Theory]
    [InlineData(null)]
    [InlineData("relative-config")]
    public void DiscoveryUsesUserSkillDirectoriesWhenOverridesAreMissingOrRelative(string? path)
    {
        var rows = McpHarnessDiscovery.Read(scratch.FullName, scratch.FullName, _ => path)
            .ToDictionary(row => row.Kind);

        Assert.Equal(Path.Combine(scratch.FullName, ".codex", "skills"), rows[McpHarnessKind.CODEX].SkillDirectory);
        Assert.Equal(Path.Combine(scratch.FullName, ".claude", "skills"), rows[McpHarnessKind.CLAUDE_CODE].SkillDirectory);
        Assert.Equal(Path.Combine(scratch.FullName, ".claude.json"), rows[McpHarnessKind.CLAUDE_CODE].ConfigPath);
        Assert.Equal(Path.Combine(scratch.FullName, ".dsh", "skills"), rows[McpHarnessKind.DEEPSEEK_DESKTOP].SkillDirectory);
        Assert.Equal(rows[McpHarnessKind.DEEPSEEK_DESKTOP].SkillDirectory, rows[McpHarnessKind.DEEPSEEK_WEB].SkillDirectory);
        Assert.Equal(Path.Combine(scratch.FullName, ".gemini", "config", "skills"), rows[McpHarnessKind.ANTIGRAVITY].SkillDirectory);
        Assert.Equal(Path.Combine(scratch.FullName, ".gemini", "config", "mcp_config.json"), rows[McpHarnessKind.ANTIGRAVITY].ConfigPath);
        Assert.Equal(Path.Combine(scratch.FullName, ".workbuddy", "skills"), rows[McpHarnessKind.WORKBUDDY].SkillDirectory);
        Assert.Equal(Path.Combine(scratch.FullName, ".workbuddy", "mcp.json"), rows[McpHarnessKind.WORKBUDDY].ConfigPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiscoveryRecognizesUserConfigurationWithoutPath(bool claudeUsesConfigFile)
    {
        Directory.CreateDirectory(Path.Combine(scratch.FullName, ".codex"));
        if (claudeUsesConfigFile)
        {
            File.WriteAllText(Path.Combine(scratch.FullName, ".claude.json"), "{}");
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(scratch.FullName, ".claude"));
        }

        var web = Directory.CreateDirectory(Path.Combine(scratch.FullName, ".dsh", "profiles", "web"));
        File.WriteAllText(Path.Combine(web.FullName, "package.json"), "{}");
        var antigravity = Directory.CreateDirectory(Path.Combine(scratch.FullName, ".gemini", "config"));
        File.WriteAllText(Path.Combine(antigravity.FullName, "mcp_config.json"), "{}");
        Directory.CreateDirectory(Path.Combine(scratch.FullName, ".workbuddy"));

        var rows = McpHarnessDiscovery.Read(scratch.FullName, scratch.FullName, _ => null).ToDictionary(row => row.Kind);

        Assert.True(rows[McpHarnessKind.CODEX].Installed);
        Assert.True(rows[McpHarnessKind.CLAUDE_CODE].Installed);
        Assert.True(rows[McpHarnessKind.DEEPSEEK_WEB].Installed);
        Assert.True(rows[McpHarnessKind.ANTIGRAVITY].Installed);
        Assert.True(rows[McpHarnessKind.WORKBUDDY].Installed);
    }

    [Fact]
    public void DiscoveryUsesAbsoluteCodexClaudeAndDeepSeekOverrides()
    {
        var codex = Path.Combine(scratch.FullName, "codex-config");
        var claude = Path.Combine(scratch.FullName, "claude-config");
        var deepSeek = Path.Combine(scratch.FullName, "dsh-config");
        Directory.CreateDirectory(codex);
        Directory.CreateDirectory(claude);
        var desktop = Directory.CreateDirectory(Path.Combine(deepSeek, "profiles", "desktop"));
        File.WriteAllText(Path.Combine(desktop.FullName, "package.json"), "{}");
        var rows = McpHarnessDiscovery.Read(scratch.FullName, scratch.FullName, variable => variable switch
        {
            "CODEX_HOME" => codex,
            "CLAUDE_CONFIG_DIR" => claude,
            "DSH_HOME" => deepSeek,
            _ => null
        }).ToDictionary(row => row.Kind);

        Assert.Equal(Path.Combine(codex, "config.toml"), rows[McpHarnessKind.CODEX].ConfigPath);
        Assert.Equal(Path.Combine(codex, "skills"), rows[McpHarnessKind.CODEX].SkillDirectory);
        Assert.Equal(Path.Combine(claude, ".claude.json"), rows[McpHarnessKind.CLAUDE_CODE].ConfigPath);
        Assert.Equal(Path.Combine(claude, "skills"), rows[McpHarnessKind.CLAUDE_CODE].SkillDirectory);
        Assert.Equal(Path.Combine(deepSeek, "skills"), rows[McpHarnessKind.DEEPSEEK_DESKTOP].SkillDirectory);
        Assert.Equal(rows[McpHarnessKind.DEEPSEEK_DESKTOP].SkillDirectory, rows[McpHarnessKind.DEEPSEEK_WEB].SkillDirectory);
        Assert.True(rows[McpHarnessKind.CODEX].Installed);
        Assert.True(rows[McpHarnessKind.CLAUDE_CODE].Installed);
        Assert.True(rows[McpHarnessKind.DEEPSEEK_DESKTOP].Installed);
    }

    [Fact]
    public async Task ConcurrentFirstInstallsPublishOneIdenticalCopy()
    {
        var otherFolder = Directory.CreateDirectory(Path.Combine(SkillDirectory, "other-skill"));
        var otherFile = Path.Combine(otherFolder.FullName, "SKILL.md");
        await File.WriteAllTextAsync(otherFile, "Keep this Skill.");

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => InstallAsync()));

        Assert.Single(results, result => result == McpHarnessSkillInstallResult.INSTALLED);
        Assert.All(results.Where(result => result != McpHarnessSkillInstallResult.INSTALLED),
            result => Assert.Equal(McpHarnessSkillInstallResult.ALREADY_INSTALLED, result));
        Assert.Equal(await ReadBundledSkillAsync(), await File.ReadAllBytesAsync(SkillPath));
        Assert.Equal("Keep this Skill.", await File.ReadAllTextAsync(otherFile));
        Assert.Equal(SkillPath, Assert.Single(Directory.GetFileSystemEntries(SkillFolder)));
    }

    [Fact]
    public async Task IdenticalSkillKeepsItsFileTimestamp()
    {
        Assert.Equal(McpHarnessSkillInstallResult.INSTALLED, await InstallAsync());
        File.SetLastWriteTimeUtc(SkillPath, new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var timestamp = File.GetLastWriteTimeUtc(SkillPath);

        Assert.Equal(McpHarnessSkillInstallResult.ALREADY_INSTALLED,
            await InstallAsync((_, _) => throw new InvalidOperationException("Identical files need no confirmation.")));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(SkillPath));
    }

    [Fact]
    public async Task ReplacesOnlyTheConfirmedSkillFile()
    {
        Directory.CreateDirectory(SkillFolder);
        var extra = Path.Combine(SkillFolder, "notes.md");
        await File.WriteAllTextAsync(extra, "Keep these notes.");
        await File.WriteAllTextAsync(SkillPath, "Custom Skill");

        Assert.Equal(McpHarnessSkillInstallResult.CANCELLED, await InstallAsync((path, _) =>
        {
            Assert.Equal(SkillPath, path);
            return Task.FromResult(false);
        }));
        Assert.Equal("Custom Skill", await File.ReadAllTextAsync(SkillPath));

        Assert.Equal(McpHarnessSkillInstallResult.INSTALLED, await InstallAsync((path, _) =>
        {
            Assert.Equal(SkillPath, path);
            return Task.FromResult(true);
        }));
        Assert.Equal(await ReadBundledSkillAsync(), await File.ReadAllBytesAsync(SkillPath));
        Assert.Equal("Keep these notes.", await File.ReadAllTextAsync(extra));
        Assert.Equal(new[] { SkillPath, extra }, Directory.GetFileSystemEntries(SkillFolder).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task PreservesAFileThatChangedDuringConfirmation()
    {
        Directory.CreateDirectory(SkillFolder);
        await File.WriteAllTextAsync(SkillPath, "Custom Skill");

        var error = await Assert.ThrowsAsync<McpOperationException>(() => InstallAsync(async (path, token) =>
        {
            await File.WriteAllTextAsync(path, "User edited the Skill", token);
            return true;
        }));

        Assert.Equal(McpHarnessSkillInstaller.TARGET_CHANGED, error.Code);
        Assert.Equal("User edited the Skill", await File.ReadAllTextAsync(SkillPath));
        Assert.Equal(SkillPath, Assert.Single(Directory.GetFileSystemEntries(SkillFolder)));
    }

    [Fact]
    public async Task RejectsAnOccupiedFilePath()
    {
        Directory.CreateDirectory(SkillPath);
        var inside = Path.Combine(SkillPath, "keep.txt");
        await File.WriteAllTextAsync(inside, "Keep this item.");

        var error = await Assert.ThrowsAsync<McpOperationException>(() => InstallAsync());

        Assert.Equal(McpHarnessSkillInstaller.PATH_CONFLICT, error.Code);
        Assert.Equal(SkillPath, error.Message);
        Assert.Equal("Keep this item.", await File.ReadAllTextAsync(inside));
        Assert.Equal(SkillPath, Assert.Single(Directory.GetFileSystemEntries(SkillFolder)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreservesSymbolicLinksAtTheSkillFolderOrFile(bool directoryLink)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var userDirectory = Directory.CreateDirectory(Path.Combine(scratch.FullName, "user-directory"));
        var userFile = Path.Combine(userDirectory.FullName, "SKILL.md");
        await File.WriteAllTextAsync(userFile, "User Skill");
        string linkPath;
        if (directoryLink)
        {
            Directory.CreateDirectory(SkillDirectory);
            Directory.CreateSymbolicLink(SkillFolder, userDirectory.FullName);
            linkPath = SkillFolder;
        }
        else
        {
            Directory.CreateDirectory(SkillFolder);
            File.CreateSymbolicLink(SkillPath, userFile);
            linkPath = SkillPath;
        }

        var error = await Assert.ThrowsAsync<McpOperationException>(() => InstallAsync((_, _) => Task.FromResult(true)));

        Assert.Equal(McpHarnessSkillInstaller.PATH_CONFLICT, error.Code);
        Assert.Equal(linkPath, error.Message);
        Assert.True(File.GetAttributes(linkPath).HasFlag(FileAttributes.ReparsePoint));
        Assert.Equal("User Skill", await File.ReadAllTextAsync(userFile));
    }

    [Fact]
    public async Task WriteFailurePreservesTheSkillsRootFile()
    {
        await File.WriteAllTextAsync(SkillDirectory, "Existing root file");

        await Assert.ThrowsAnyAsync<IOException>(() => InstallAsync());

        Assert.Equal("Existing root file", await File.ReadAllTextAsync(SkillDirectory));
        Assert.Equal(SkillDirectory, Assert.Single(Directory.GetFileSystemEntries(scratch.FullName)));
    }

    private Task<McpHarnessSkillInstallResult> InstallAsync(Func<string, CancellationToken, Task<bool>>? confirm = null) =>
        McpHarnessSkillInstaller.InstallAsync(SkillDirectory, confirm, CancellationToken.None);

    private static async Task<byte[]> ReadBundledSkillAsync()
    {
        using var source = typeof(McpHarnessSkillInstaller).Assembly.GetManifestResourceStream(McpHarnessSkillInstaller.RESOURCE_NAME);
        Assert.NotNull(source);
        using var contents = new MemoryStream();
        await source.CopyToAsync(contents);
        return contents.ToArray();
    }

    public void Dispose() => scratch.Delete(recursive: true);
}
