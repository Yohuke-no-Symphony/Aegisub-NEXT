using System.Text;
using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings;

namespace AegiNext.Desktop.Tests.Settings.Transfer;

/// <summary>Verify the recovery of original backups upon next startup, cross-service log restoration, and full rollback operations.</summary>
[Collection("Workspace session")]
public sealed class UserSettingsRestoreServiceTests
{
    [Fact]
    public async Task ImportLeavesTheCurrentLayoutAndWorkspaceFieldsOnThisDevice()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var preferences = new WorkbenchPreferencesStore(directory.Path);
        await preferences.SaveAsync(new() { TimelineHeaderWidth = 220, TimelineStepEnabled = false });
        var timingLayout = WorkspaceLayoutPresets.BuiltIn.Single(preset => preset.Id == WorkspaceLayoutPresets.TIMING).Layout;
        var local = new WorkspaceLayoutFile
        {
            Current = timingLayout,
            CurrentPresetId = "user-local",
            Presets = [new("user-local", "Local layout", false, timingLayout)]
        };
        await File.WriteAllBytesAsync(Path.Combine(directory.Path, "layouts.json"), WorkspaceLayoutStore.Serialize(local));
        var global = Path.Combine(directory.Path, "config.user.json");
        await File.WriteAllTextAsync(global, "local workspace");
        var imported = UserSettingsTransferTestData.CreateBundle();
        var contents = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(imported));
        Assert.DoesNotContain("\"Current\"", Encoding.UTF8.GetString(contents["layouts.json"]));
        Assert.DoesNotContain("\"TimelineStepEnabled\"", Encoding.UTF8.GetString(contents["preferences.json"]));
        using var restore = new UserSettingsRestoreService(directory.Path);
        await restore.StageAsync(imported);
        restore.ApplyPending();

        using var layouts = new WorkspaceLayoutStore(directory.Path);
        var restored = layouts.LoadStrict();
        Assert.Equal(local.CurrentPresetId, restored.CurrentPresetId);
        Assert.Equal(WorkspaceLayoutStore.Fingerprint(local.Current), WorkspaceLayoutStore.Fingerprint(restored.Current));
        Assert.Equal(new[] { "user-local", "user-transfer" }, restored.Presets.Select(preset => preset.Id));
        Assert.Equal("local workspace", await File.ReadAllTextAsync(global));
        Assert.Equal(220, preferences.Load().TimelineHeaderWidth);
        Assert.False(preferences.Load().TimelineStepEnabled);
        Assert.Equal(imported.Preferences.Language, preferences.Load().Language);
    }

    /// <summary>Saving and canceling changes only affects the packets that need to be restored. The cancellation operation preserves all original configuration bytes.</summary>
    [Fact]
    public async Task StageAndCancelKeepLiveFilesAndNotifyOnlyCompletedChanges()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var original = WriteOriginalFiles(directory.Path);
        using var restore = new UserSettingsRestoreService(directory.Path);
        var changes = 0;
        restore.PendingChanged += () => changes++;

        await restore.StageAsync(UserSettingsTransferTestData.CreateBundle());
        Assert.True(restore.HasPending);
        Assert.False(restore.HasRecoveryJournal);
        AssertFiles(directory.Path, original);
        var pending = File.ReadAllBytes(PendingPath(directory.Path));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restore.StageAsync(new(), cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restore.CancelPendingAsync(cancellation.Token));
        Assert.Equal(pending, File.ReadAllBytes(PendingPath(directory.Path)));
        Assert.Equal(1, changes);

        await restore.CancelPendingAsync();
        await restore.CancelPendingAsync();
        Assert.False(restore.HasPending);
        Assert.Equal(2, changes);
        AssertFiles(directory.Path, original);
        Assert.Empty(Directory.GetFiles(RestorePath(directory.Path), "*.tmp"));
    }

    /// <summary>The complete configuration has been successfully committed. The original bytes that cannot be deserialized and the records of missing files are retained.</summary>
    [Fact]
    public async Task SuccessfulRestoreKeepsRawBackupAndAbsenceMetadata()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var original = WriteOriginalFiles(directory.Path);
        var bundle = UserSettingsTransferTestData.CreateBundle();
        using var restore = new UserSettingsRestoreService(directory.Path);
        var changes = 0;
        restore.PendingChanged += () => changes++;
        await restore.StageAsync(bundle);

        restore.ApplyPending();

        AssertPersistedFiles(directory.Path, ExpectedRestoreFiles(bundle));
        Assert.False(restore.HasPending);
        Assert.False(restore.HasRecoveryJournal);
        Assert.Equal(2, changes);
        Assert.NotNull(restore.RetentionBackupPath);
        var backup = ReadBackup(restore.RetentionBackupPath);
        foreach (var entry in backup.Files)
        {
            Assert.Equal(original[entry.Name] is not null, entry.Existed);
            if (entry.Existed)
            {
                Assert.Equal(original[entry.Name], File.ReadAllBytes(Path.Combine(restore.RetentionBackupPath, entry.Name)));
            }
            else
            {
                Assert.Equal(0, entry.Length);
                Assert.Null(entry.Sha256);
                Assert.False(File.Exists(Path.Combine(restore.RetentionBackupPath, entry.Name)));
            }
        }
        using var reopened = new UserSettingsRestoreService(directory.Path);
        Assert.Equal(restore.RetentionBackupPath, reopened.RetentionBackupPath);
    }

    /// <summary>If the replacement of any file fails, a full rollback will be performed, including the deletion of any newly created files that did not exist before. The recovery package can be retried later.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task FailureAtAnyReplacementRollsBackAndAllowsFreshServiceRetry(int failedIndex)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var original = WriteOriginalFiles(directory.Path);
        var bundle = UserSettingsTransferTestData.CreateBundle() with { Mcp = new() };
        using (var restore = new UserSettingsRestoreService(directory.Path, index =>
               {
                   if (index == failedIndex)
                   {
                       throw new IOException("Injected replacement failure.");
                   }
               }))
        {
            await restore.StageAsync(bundle);
            Assert.Throws<IOException>(restore.ApplyPending);
            AssertFiles(directory.Path, original);
            Assert.True(restore.HasPending);
            Assert.False(restore.HasRecoveryJournal);
        }
        using var reopened = new UserSettingsRestoreService(directory.Path);
        reopened.ApplyPending();
        AssertPersistedFiles(directory.Path, ExpectedRestoreFiles(bundle));
        Assert.False(reopened.HasPending);
    }

    /// <summary>When another service recovers from the interrupted logs, it first rolls back the original files. Only then will it decide whether to retry the remaining packages or not.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IndependentServiceRecoversInterruptedApplyingJournal(bool retainPending)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var original = WriteOriginalFiles(directory.Path);
        var bundle = UserSettingsTransferTestData.CreateBundle();
        var journal = await CaptureInterruptedJournalAsync(directory.Path, bundle);
        WriteFiles(directory.Path, UserSettingsBundleStore.SerializeFiles(bundle).Take(2));
        WriteJournal(directory.Path, journal);
        if (!retainPending)
        {
            File.Delete(PendingPath(directory.Path));
        }
        using var reopened = new UserSettingsRestoreService(directory.Path, _ =>
        {
            AssertFiles(directory.Path, original);
            throw new IOException("Stop after recovered rollback, before retry.");
        });

        if (retainPending)
        {
            Assert.Throws<IOException>(reopened.ApplyPending);
        }
        else
        {
            reopened.ApplyPending();
        }

        AssertFiles(directory.Path, original);
        Assert.Equal(retainPending, reopened.HasPending);
        Assert.False(reopened.HasRecoveryJournal);
    }

    /// <summary>When the committed logs are cleared across services, the newly effective configurations will not be replaced or rolled back again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommittedJournalOnlyCompletesCleanup(bool pendingAlreadyRemoved)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        _ = WriteOriginalFiles(directory.Path);
        var bundle = UserSettingsTransferTestData.CreateBundle();
        var journal = await CaptureInterruptedJournalAsync(directory.Path, bundle);
        var expected = UserSettingsBundleStore.SerializeFiles(bundle);
        WriteFiles(directory.Path, expected);
        WriteJournal(directory.Path, journal with { Phase = "committed" });
        if (pendingAlreadyRemoved)
        {
            File.Delete(PendingPath(directory.Path));
        }
        using var reopened = new UserSettingsRestoreService(directory.Path, _ =>
            throw new InvalidOperationException("Committed cleanup must not replace files."));

        reopened.ApplyPending();

        AssertPersistedFiles(directory.Path, expected);
        Assert.False(reopened.HasPending);
        Assert.False(reopened.HasRecoveryJournal);
        Assert.Equal(UserSettingsTransferFiles.ResolvePhysicalPath(BackupPath(directory.Path, journal.BackupId)),
            reopened.RetentionBackupPath);
    }

    /// <summary>Repair attempts failed due to damaged backups. Logs and packages to be restored are retained for further analysis.</summary>
    [Fact]
    public async Task DamagedBackupPreventsEveryRollbackWrite()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        _ = WriteOriginalFiles(directory.Path);
        var bundle = UserSettingsTransferTestData.CreateBundle();
        var journal = await CaptureInterruptedJournalAsync(directory.Path, bundle);
        WriteFiles(directory.Path, UserSettingsBundleStore.SerializeFiles(bundle).Take(2));
        WriteJournal(directory.Path, journal);
        var backupPath = BackupPath(directory.Path, journal.BackupId);
        var lastExisting = ReadBackup(backupPath).Files.Last(entry => entry.Existed);
        File.WriteAllBytes(Path.Combine(backupPath, lastExisting.Name), "corrupt backup"u8.ToArray());
        var before = CaptureFiles(directory.Path);
        using var reopened = new UserSettingsRestoreService(directory.Path);

        Assert.Throws<InvalidDataException>(reopened.ApplyPending);

        AssertFiles(directory.Path, before);
        Assert.True(reopened.HasPending);
        Assert.True(reopened.HasRecoveryJournal);
    }

    /// <summary>Log entries, backup path records, and accidental backups of missing files cannot be used to trigger recovery operations.</summary>
    [Theory]
    [InlineData("unknownJournalField")]
    [InlineData("backupPath")]
    [InlineData("unexpectedAbsentBackup")]
    public async Task UntrustedRecoveryMetadataIsRejectedBeforeLiveWrites(string invalidCase)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        _ = WriteOriginalFiles(directory.Path);
        var journal = await CaptureInterruptedJournalAsync(directory.Path, UserSettingsTransferTestData.CreateBundle());
        WriteJournal(directory.Path, journal);
        var backupPath = BackupPath(directory.Path, journal.BackupId);
        if (invalidCase == "unknownJournalField")
        {
            var text = File.ReadAllText(JournalPath(directory.Path));
            File.WriteAllText(JournalPath(directory.Path), text[..^1] + ",\"Unexpected\":true}", Encoding.UTF8);
        }
        else if (invalidCase == "backupPath")
        {
            var backup = ReadBackup(backupPath);
            var altered = backup with { Files = backup.Files.SetItem(0, new("../preferences.json", false, 0, null)) };
            File.WriteAllBytes(Path.Combine(backupPath, "backup.json"), SettingsTransferJson.Serialize(altered, 65536));
        }
        else
        {
            File.WriteAllBytes(Path.Combine(backupPath, "preferences.json"), "unexpected"u8.ToArray());
        }
        var before = CaptureFiles(directory.Path);
        using var reopened = new UserSettingsRestoreService(directory.Path);

        Assert.Throws<InvalidDataException>(reopened.ApplyPending);

        AssertFiles(directory.Path, before);
        Assert.True(reopened.HasRecoveryJournal);
    }

    /// <summary>The symbol root directory and parent directory aliases specified by the user are mapped to the same physical recovery target.</summary>
    [Fact]
    public async Task ExplicitRootAliasResolvesTargetAncestorsAndAppliesToPhysicalFiles()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var physicalParent = Path.Combine(directory.Path, "physical");
        var physical = Path.Combine(physicalParent, "personal");
        Directory.CreateDirectory(physical);
        var alias = Path.Combine(directory.Path, "alias");
        Directory.CreateSymbolicLink(alias, physicalParent);
        try
        {
            var aliasRoot = Path.Combine(alias, "personal");
            Assert.Equal(UserSettingsTransferFiles.ResolvePhysicalPath(physical), UserSettingsTransferFiles.ResolvePhysicalPath(aliasRoot));
            var bundle = UserSettingsTransferTestData.CreateBundle();
            using var restore = new UserSettingsRestoreService(aliasRoot);
            await restore.StageAsync(bundle);
            restore.ApplyPending();
            AssertPersistedFiles(physical, ExpectedRestoreFiles(bundle));
            Assert.False(restore.HasPending);
        }
        finally
        {
            Directory.Delete(alias);
        }
    }

    /// <summary>Both attempts to link the controlled recovery sub-directory with the actual configuration file failed. The external target bytes remain unaffected.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlledDirectoryAndLiveFileLinksCannotRedirectRestore(bool liveFile)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var outside = Path.Combine(directory.Path, "outside");
        Directory.CreateDirectory(outside);
        var original = "outside original"u8.ToArray();
        var outsideFile = Path.Combine(outside, "preferences.json");
        File.WriteAllBytes(outsideFile, original);
        var link = liveFile ? Path.Combine(directory.Path, "preferences.json") : RestorePath(directory.Path);
        if (liveFile)
        {
            File.CreateSymbolicLink(link, outsideFile);
        }
        else
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        try
        {
            if (liveFile)
            {
                using var restore = new UserSettingsRestoreService(directory.Path);
                await restore.StageAsync(new());
                Assert.Throws<InvalidDataException>(restore.ApplyPending);
                Assert.False(restore.HasRecoveryJournal);
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => new UserSettingsRestoreService(directory.Path));
            }
            Assert.Equal(original, File.ReadAllBytes(outsideFile));
        }
        finally
        {
            if (liveFile)
            {
                File.Delete(link);
            }
            else
            {
                Directory.Delete(link);
            }
        }
    }

    /// <summary>Conflicts related to cross-service file locks, as well as invalid packages that need recovery, all failed before the log was created. Therefore, no changes will be made to the configuration.</summary>
    [Fact]
    public async Task FileLockConflictAndInvalidPendingKeepLiveConfiguration()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var original = WriteOriginalFiles(directory.Path);
        using var restore = new UserSettingsRestoreService(directory.Path);
        await restore.StageAsync(new());
        var pending = File.ReadAllBytes(PendingPath(directory.Path));
        using (var fileLock = new FileStream(Path.Combine(RestorePath(directory.Path), "lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => restore.StageAsync(UserSettingsTransferTestData.CreateBundle()));
        }
        Assert.Equal(pending, File.ReadAllBytes(PendingPath(directory.Path)));
        File.WriteAllBytes(PendingPath(directory.Path), "invalid zip"u8.ToArray());

        Assert.Throws<InvalidDataException>(restore.ApplyPending);

        AssertFiles(directory.Path, original);
        Assert.True(restore.HasPending);
        Assert.False(restore.HasRecoveryJournal);
    }

    /// <summary>v3 When the tag is omitted, the number of bytes in the local tag file remains unchanged, and the state with missing tags also remains the same.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OmittedTagStageAndRestoreLeavesTheTagLibraryBytesAndAbsenceUnchanged(bool tagFileExists)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var path = Path.Combine(directory.Path, "subtitle-color-tags.json");
        var original = "existing tag library raw bytes"u8.ToArray();
        if (tagFileExists)
        {
            await File.WriteAllBytesAsync(path, original);
        }
        var bundle = UserSettingsTransferTestData.CreateBundle() with { ColorTags = null };
        using (var restore = new UserSettingsRestoreService(directory.Path))
        {
            await restore.StageAsync(bundle);
            Assert.Null((await UserSettingsBundleStore.LoadAsync(PendingPath(directory.Path))).ColorTags);
        }
        using var reopened = new UserSettingsRestoreService(directory.Path);
        reopened.ApplyPending();

        AssertPersistedFiles(directory.Path, ExpectedRestoreFiles(bundle));
        Assert.Equal(tagFileExists, File.Exists(path));
        if (tagFileExists)
        {
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
        }
    }

    private static async Task<UserSettingsRestoreJournal> CaptureInterruptedJournalAsync(string directory, UserSettingsBundle bundle)
    {
        byte[]? journal = null;
        using var restore = new UserSettingsRestoreService(directory, index =>
        {
            if (index == 3)
            {
                journal = File.ReadAllBytes(JournalPath(directory));
                throw new IOException("Injected interrupted restore.");
            }
        });
        await restore.StageAsync(bundle);
        Assert.Throws<IOException>(restore.ApplyPending);
        Assert.NotNull(journal);
        return SettingsTransferJson.Deserialize<UserSettingsRestoreJournal>(journal, 65536);
    }

    private static Dictionary<string, byte[]?> WriteOriginalFiles(string directory)
    {
        var content = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        for (var index = 0; index < UserSettingsBundleStore.Files.Length; index++)
        {
            var file = UserSettingsBundleStore.Files[index];
            var bytes = file.Name is "preferences.json" or "subtitle-color-tags.json" ? null : Encoding.UTF8.GetBytes("original raw bytes: " + file.Name);
            content.Add(file.Name, bytes);
            if (bytes is not null)
            {
                File.WriteAllBytes(Path.Combine(directory, file.Name), bytes);
            }
        }
        return content;
    }

    private static Dictionary<string, byte[]?> CaptureFiles(string directory)
    {
        return UserSettingsBundleStore.Files.ToDictionary(file => file.Name, file =>
            File.Exists(Path.Combine(directory, file.Name)) ? File.ReadAllBytes(Path.Combine(directory, file.Name)) : null, StringComparer.Ordinal);
    }

    private static void WriteFiles(string directory, IEnumerable<KeyValuePair<string, byte[]>> content)
    {
        foreach (var (name, bytes) in content)
        {
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
        }
    }

    private static void AssertFiles(string directory, IEnumerable<KeyValuePair<string, byte[]?>> expected)
    {
        foreach (var (name, bytes) in expected)
        {
            var path = Path.Combine(directory, name);
            if (bytes is null)
            {
                Assert.False(File.Exists(path));
            }
            else
            {
                Assert.Equal(bytes, File.ReadAllBytes(path));
            }
        }
    }

    private static Dictionary<string, byte[]> ExpectedRestoreFiles(UserSettingsBundle bundle)
    {
        var files = UserSettingsBundleStore.SerializeFiles(bundle);
        files["preferences.json"] = WorkspaceSettingsTransfer.RestorePreferences(files["preferences.json"], new());
        files["layouts.json"] = WorkspaceLayoutStore.Serialize(new() { Presets = bundle.Layouts.Presets });
        return files;
    }

    private static void AssertPersistedFiles(string directory, IReadOnlyDictionary<string, byte[]> expected)
    {
        foreach (var (name, bytes) in expected)
        {
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(directory, name)));
        }
    }

    private static UserSettingsRestoreBackup ReadBackup(string path)
    {
        return SettingsTransferJson.Deserialize<UserSettingsRestoreBackup>(File.ReadAllBytes(Path.Combine(path, "backup.json")), 65536);
    }

    private static void WriteJournal(string directory, UserSettingsRestoreJournal journal)
    {
        File.WriteAllBytes(JournalPath(directory), SettingsTransferJson.Serialize(journal, 65536));
    }

    private static string RestorePath(string directory)
    {
        return Path.Combine(directory, ".settings-restore");
    }

    private static string PendingPath(string directory)
    {
        return Path.Combine(RestorePath(directory), "pending.aegisettings");
    }

    private static string JournalPath(string directory)
    {
        return Path.Combine(RestorePath(directory), "journal.json");
    }

    private static string BackupPath(string directory, Guid id)
    {
        return Path.Combine(RestorePath(directory), "backups", id.ToString("N"));
    }
}
