using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Desktop.Startup;

namespace AegiNext.Desktop.Tests.Settings.Transfer;

[Collection("Workspace session")]
public sealed class UserSettingsRestoreV3Tests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void LegacyPendingAppliesPreferencesWithoutInspectingTheNewManifest(int version)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var paths = new PersonalLibraryPaths(directory.Path);
        Directory.CreateDirectory(paths.EffectLibraryDirectory);
        var manifestPath = paths.EffectLibraryManifestFile;
        File.WriteAllText(manifestPath, "damaged new manifest");
        var preferencesPath = Path.Combine(directory.Path, "preferences.json");
        File.WriteAllText(preferencesPath, "original preferences");
        var restoreDirectory = Path.Combine(directory.Path, ".settings-restore");
        Directory.CreateDirectory(restoreDirectory);
        var pendingPath = Path.Combine(restoreDirectory, "pending.aegisettings");
        var pending = UserSettingsTransferTestData.CreateLegacyArchive(version);
        File.WriteAllBytes(pendingPath, pending);
        using var restore = new UserSettingsRestoreService(directory.Path);

        restore.ApplyPending();

        Assert.Equal("zh-CN", WorkbenchPreferencesStore.Deserialize(File.ReadAllBytes(preferencesPath)).Language);
        Assert.Equal("damaged new manifest", File.ReadAllText(manifestPath));
        Assert.False(File.Exists(pendingPath));
        Assert.False(restore.HasPending);
        Assert.False(restore.HasRecoveryJournal);
        Assert.NotNull(restore.RetentionBackupPath);
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("danglingLink")]
    public void LegacyPendingLeavesNonRegularManifestUntouched(string kind)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var paths = new PersonalLibraryPaths(directory.Path);
        Directory.CreateDirectory(paths.EffectLibraryDirectory);
        if (kind == "directory")
        {
            Directory.CreateDirectory(paths.EffectLibraryManifestFile);
        }
        else
        {
            File.CreateSymbolicLink(paths.EffectLibraryManifestFile, Path.Combine(directory.Path, "missing-manifest"));
        }
        var restoreDirectory = Path.Combine(directory.Path, ".settings-restore");
        Directory.CreateDirectory(restoreDirectory);
        var pending = UserSettingsTransferTestData.CreateLegacyArchive(2);
        var pendingPath = Path.Combine(restoreDirectory, "pending.aegisettings");
        File.WriteAllBytes(pendingPath, pending);
        using var restore = new UserSettingsRestoreService(directory.Path);

        restore.ApplyPending();

        Assert.False(File.Exists(pendingPath));
        Assert.True(File.Exists(Path.Combine(directory.Path, "preferences.json")));
        Assert.True(kind == "directory" ? Directory.Exists(paths.EffectLibraryManifestFile) :
            new FileInfo(paths.EffectLibraryManifestFile).LinkTarget is not null);
        Assert.False(restore.HasRecoveryJournal);
    }

    [Fact]
    public async Task NewSettingsRestoreLeavesAllEffectLibraryFilesUntouched()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var paths = new PersonalLibraryPaths(directory.Path);
        Directory.CreateDirectory(paths.EffectLibraryDirectory);
        File.WriteAllText(paths.EffectLibraryManifestFile, "new library manifest");
        File.WriteAllText(paths.LegacyStyleFile, "legacy style bytes");
        File.WriteAllText(paths.LegacyEffectFile, "legacy effect bytes");
        File.WriteAllText(paths.ExportPresetFile, "existing export presets");
        using var restore = new UserSettingsRestoreService(directory.Path);
        var bundle = UserSettingsTransferTestData.CreateBundle();
        await restore.StageAsync(bundle);

        restore.ApplyPending();

        Assert.Equal("new library manifest", File.ReadAllText(paths.EffectLibraryManifestFile));
        Assert.Equal("legacy style bytes", File.ReadAllText(paths.LegacyStyleFile));
        Assert.Equal("legacy effect bytes", File.ReadAllText(paths.LegacyEffectFile));
        Assert.Equal("existing export presets", File.ReadAllText(paths.ExportPresetFile));
        Assert.False(restore.HasPending);
        var backup = SettingsTransferJson.Deserialize<UserSettingsRestoreBackup>(
            File.ReadAllBytes(Path.Combine(restore.RetentionBackupPath!, "backup.json")), 65536);
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, backup.Version);
        Assert.Equal(UserSettingsBundleStore.GetFiles(backup.Version).Length, backup.Files.Length);
        Assert.DoesNotContain(backup.Files, file => file.Name is "subtitle-styles.aegistyles" or "effect-scripts.json" or "export-presets.aegiexports");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void LegacyPendingRestoresOnlySettingsAndNeverBacksUpResources(int version)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var paths = new PersonalLibraryPaths(directory.Path);
        var originals = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [Path.GetFileName(paths.ExportPresetFile)] = "local export presets"u8.ToArray(),
            [Path.GetFileName(paths.LegacyStyleFile)] = "original styles"u8.ToArray(),
            [Path.GetFileName(paths.LegacyEffectFile)] = "original effects"u8.ToArray()
        };
        foreach (var (name, content) in originals)
        {
            File.WriteAllBytes(Path.Combine(directory.Path, name), content);
        }
        var restoreDirectory = Path.Combine(directory.Path, ".settings-restore");
        Directory.CreateDirectory(restoreDirectory);
        var entries = UserSettingsTransferTestData.ReadArchive(UserSettingsTransferTestData.CreateLegacyArchive(version));
        entries["export-presets.aegiexports"] = [0xFF];
        var bytes = UserSettingsTransferTestData.WriteArchive(entries);
        var pendingPath = Path.Combine(restoreDirectory, "pending.aegisettings");
        File.WriteAllBytes(pendingPath, bytes);
        using var restore = new UserSettingsRestoreService(directory.Path);

        restore.ApplyPending();

        foreach (var (name, content) in originals)
        {
            Assert.Equal(content, File.ReadAllBytes(Path.Combine(directory.Path, name)));
        }
        Assert.False(File.Exists(pendingPath));
        Assert.False(restore.HasPending);
        Assert.Equal("zh-CN", WorkbenchPreferencesStore.Deserialize(File.ReadAllBytes(Path.Combine(directory.Path, "preferences.json"))).Language);
        Assert.False(File.Exists(Path.Combine(restore.RetentionBackupPath!, "export-presets.aegiexports")));
        Assert.False(restore.HasRecoveryJournal);
        Assert.NotNull(restore.RetentionBackupPath);
        Assert.False(File.Exists(paths.EffectLibraryManifestFile));
    }

    [Theory]
    [InlineData(1, "applying", false)]
    [InlineData(1, "applying", true)]
    [InlineData(1, "committed", false)]
    [InlineData(1, "committed", true)]
    [InlineData(2, "applying", false)]
    [InlineData(2, "applying", true)]
    [InlineData(2, "committed", false)]
    [InlineData(2, "committed", true)]
    [InlineData(3, "applying", true)]
    [InlineData(4, "committed", true)]
    [InlineData(5, "applying", false)]
    [InlineData(5, "applying", true)]
    [InlineData(5, "committed", true)]
    public void LegacyJournalRecoversItsOwnFileSetWithoutTouchingTheNewLibrary(int version, string phase, bool retainPending)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var paths = new PersonalLibraryPaths(directory.Path);
        Directory.CreateDirectory(paths.EffectLibraryDirectory);
        File.WriteAllText(paths.EffectLibraryManifestFile, "active new manifest");
        var pending = UserSettingsTransferTestData.CreateLegacyArchive(version);
        var expected = UserSettingsTransferTestData.ReadArchive(pending);
        expected.Remove("manifest.json");
        var restoreDirectory = Path.Combine(directory.Path, ".settings-restore");
        var id = Guid.NewGuid();
        var backupDirectory = Path.Combine(restoreDirectory, "backups", id.ToString("N"));
        Directory.CreateDirectory(backupDirectory);
        var originals = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        var entries = ImmutableArray.CreateBuilder<UserSettingsRestoreEntry>();
        foreach (var name in expected.Keys)
        {
            var original = name == "preferences.json" ? null : Encoding.UTF8.GetBytes("old raw bytes: " + name);
            originals.Add(name, original);
            if (original is not null)
            {
                File.WriteAllBytes(Path.Combine(directory.Path, name), original);
                File.WriteAllBytes(Path.Combine(backupDirectory, name), original);
            }
            entries.Add(new(name, original is not null, original?.Length ?? 0,
                original is null ? null : Convert.ToHexString(SHA256.HashData(original))));
        }
        var tagsBefore = "tag library outside legacy transaction"u8.ToArray();
        if (version == 1)
        {
            File.WriteAllBytes(paths.ColorTagFile, tagsBefore);
        }
        var backup = new UserSettingsRestoreBackup { Version = version, Id = id, Files = entries.ToImmutable() };
        File.WriteAllBytes(Path.Combine(backupDirectory, "backup.json"), SettingsTransferJson.Serialize(backup, 65536));
        var journal = new UserSettingsRestoreJournal
        {
            Version = version, BackupId = id, PendingSha256 = Convert.ToHexString(SHA256.HashData(pending)), Phase = phase
        };
        File.WriteAllBytes(Path.Combine(restoreDirectory, "journal.json"), SettingsTransferJson.Serialize(journal, 65536));
        foreach (var (name, content) in phase == "committed" ? expected : expected.Take(2))
        {
            File.WriteAllBytes(Path.Combine(directory.Path, name), content);
        }
        if (retainPending)
        {
            File.WriteAllBytes(Path.Combine(restoreDirectory, "pending.aegisettings"), pending);
        }
        using var restore = new UserSettingsRestoreService(directory.Path);
        restore.ApplyPending();

        Assert.Equal("active new manifest", File.ReadAllText(paths.EffectLibraryManifestFile));
        Assert.False(restore.HasRecoveryJournal);
        Assert.False(restore.HasPending);
        foreach (var name in expected.Keys)
        {
            if (phase == "applying" && retainPending && UserSettingsBundleStore.Files.Any(file => file.Name == name))
            {
                Assert.True(File.Exists(Path.Combine(directory.Path, name)));
                continue;
            }
            var wanted = phase == "committed" ? expected[name] : originals[name];
            Assert.Equal(wanted is not null, File.Exists(Path.Combine(directory.Path, name)));
            if (wanted is not null)
            {
                Assert.Equal(wanted, File.ReadAllBytes(Path.Combine(directory.Path, name)));
            }
        }
        if (version == 1)
        {
            Assert.Equal(tagsBefore, File.ReadAllBytes(paths.ColorTagFile));
        }
    }
}
