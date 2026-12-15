using AegiNext.Core.Presets;
using System.IO.Compression;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Desktop.Startup;
using AegiNext.Export.Presets;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the snapshot of the switching interface, full preview, shared state to be restored, and disable isolation.</summary>
public sealed class TransferSettingsUiTests
{
    /// <summary>Export the settings and real-time layout before selecting the frozen file, and exclude the individual effect libraries.</summary>
    [AvaloniaFact]
    public async Task ExportFreezesPreferencesLibrariesAndLiveLayoutBeforePicker()
    {
        await WithSettingsAsync(async (context, coordinator, window, dialogs, outputDirectory) =>
        {
            var original = new VideoExportPreset(Guid.NewGuid(), "Daily", new());
            await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(original));
            await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new SubtitleStylePreset(Guid.NewGuid(), "Personal style", new())));
            var preferences = context.Preferences;
            var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialogs.Inner.PendingSaveSelection = pending;
            var path = Path.Combine(outputDirectory, "backup.aegisettings");
            UiTestActions.Click(window, "ExportUserSettingsButton");
            var completion = coordinator.TransferCompletion;
            try
            {
                Assert.Equal(1, dialogs.Inner.SaveCount);
                Assert.False(UiTestActions.Find<Button>(window, "ImportUserSettingsButton").IsEffectivelyEnabled);
                context.UpdatePreferences(value => value with { Volume = 0.25f });
                await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(original with { Name = "Changed" }));
                pending.TrySetResult(path);
                await completion.WaitAsync(TimeSpan.FromSeconds(5));

                var exported = await UserSettingsBundleStore.LoadAsync(path);
                Assert.Equal(preferences, exported.Preferences);
                Assert.Equal(original, Assert.Single(exported.ExportPresets.Presets));
                Assert.Equal("Live layout", Assert.Single(exported.Layouts.Presets).Name);
                Assert.Equal(".aegisettings", dialogs.Inner.SaveExtension);
                using var archive = ZipFile.OpenRead(path);
                Assert.Equal(5, archive.Entries.Count);
                Assert.DoesNotContain(archive.Entries, entry => entry.FullName is "subtitle-styles.aegistyles" or "effect-scripts.json");
                Assert.False(window.ViewModel.HasError);
            }
            finally
            {
                pending.TrySetResult(null);
                await completion;
            }
        }, captureLayout: CreateLayout);
    }

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task LegacySettingsPreviewExplainsIgnoredMaterialsAndStagesOnlyVersionThree(int version)
    {
        await WithSettingsAsync(async (context, coordinator, window, dialogs, outputDirectory) =>
        {
            var styles = context.StyleLibrary.Snapshot;
            var effects = context.EffectScriptLibrary.Snapshot;
            var imported = new UserSettingsBundle
            {
                Preferences = context.Preferences with { Volume = 0.2f },
                ExportPresets = new() { Presets = [new(Guid.NewGuid(), "Legacy export", new())] },
                Layouts = CreateLayout(),
                ColorTags = version == 1 ? null : new()
            };
            var path = Path.Combine(outputDirectory, "legacy.aegisettings");
            WriteLegacySettingsFile(path, imported, version);
            dialogs.Inner.OpenPath = path;

            UiTestActions.Click(window, "ImportUserSettingsButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(window.ViewModel.Transfer.HasPreview);
            Assert.True(window.ViewModel.Transfer.HasIgnoredLegacyMaterials);
            Assert.Equal(Localization.Format("Settings.TransferPreviewSummary", 1, 1), window.ViewModel.Transfer.PreviewSummary);
            var notice = UiTestActions.Find<TextBlock>(window, "UserSettingsLegacyMaterialsNotice");
            Assert.True(notice.IsVisible);
            Assert.Equal(Localization.Get("Settings.TransferLegacyMaterialsIgnored"), notice.Text);

            UiTestActions.Click(window, "StageSettingsRestoreButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Same(styles, context.StyleLibrary.Snapshot);
            Assert.Same(effects, context.EffectScriptLibrary.Snapshot);
            var pendingPath = Path.Combine(context.PreferencesStore.DirectoryPath, ".settings-restore", "pending.aegisettings");
            var pending = await UserSettingsBundleStore.LoadAsync(pendingPath);
            Assert.Equal(3, pending.SourceVersion);
            Assert.Equal(version == 1, pending.ColorTags is null);
            using var archive = ZipFile.OpenRead(pendingPath);
            Assert.DoesNotContain(archive.Entries, entry => entry.FullName is "subtitle-styles.aegistyles" or "effect-scripts.json");
        });
    }

    /// <summary>Confirm to close the process only once for a proper exit process. The window will be retained for later use, and the current configuration will remain unchanged.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StageRestoreSharesPendingStateAndHonorsRestartDecision(bool restart)
    {
        var exitRequests = 0;
        await WithSettingsAsync(async (context, coordinator, window, dialogs, outputDirectory) =>
        {
            var preferences = context.Preferences;
            var library = context.ExportPresetLibrary.Snapshot;
            var imported = new UserSettingsBundle
            {
                Preferences = preferences with
                {
                    Volume = 0.15f,
                    Projects = preferences.Projects with { WorkspaceRoot = Path.Combine(outputDirectory, "ImportedProjects") }
                },
                ExportPresets = new() { Presets = [new(Guid.NewGuid(), "Imported", new())] },
                Layouts = CreateLayout()
            };
            var path = Path.Combine(outputDirectory, "restore.aegisettings");
            await UserSettingsBundleStore.SaveAsync(imported, path);
            dialogs.Inner.OpenPath = path;
            dialogs.RestartChoice = restart;
            using var other = new SettingsWindowCoordinator(context, _ => new TransferSettingsDialogStub());
            await other.OpenAsync(Assert.IsType<Window>(window.Owner), page: SettingsPage.TRANSFER);
            try
            {
                UiTestActions.Click(window, "ImportUserSettingsButton");
                await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(window.ViewModel.Transfer.HasPreview);
                Assert.True(UiTestActions.Find<CheckBox>(window, "KeepWorkspaceRootToggle").IsChecked);
                Assert.Equal("restore.aegisettings", window.ViewModel.Transfer.FileName);
                Assert.Equal(preferences, context.Preferences);
                Assert.False(context.SettingsRestore.HasPending);
                CaptureTransfer(window, "preview");

                UiTestActions.Click(window, "StageSettingsRestoreButton");
                await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
                Dispatcher.UIThread.RunJobs();
                Assert.True(context.SettingsRestore.HasPending);
                Assert.True(window.ViewModel.Transfer.HasPending);
                Assert.True(other.Window!.ViewModel.Transfer.HasPending);
                Assert.Same(library, context.ExportPresetLibrary.Snapshot);
                Assert.Equal(preferences, context.Preferences);
                Assert.Equal(1, dialogs.RestartRequests);
                Assert.Equal(restart ? 1 : 0, exitRequests);
                var staged = await UserSettingsBundleStore.LoadAsync(Path.Combine(context.PreferencesStore.DirectoryPath,
                    ".settings-restore", "pending.aegisettings"));
                Assert.Equal(preferences.Projects.WorkspaceRoot, staged.Preferences.Projects.WorkspaceRoot);
                Assert.Equal(imported.Preferences.Volume, staged.Preferences.Volume);
                CaptureTransfer(window, "pending");

                UiTestActions.Click(window, "CancelSettingsRestoreButton");
                await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
                Dispatcher.UIThread.RunJobs();
                Assert.False(context.SettingsRestore.HasPending);
                Assert.False(other.Window.ViewModel.Transfer.HasPending);
            }
            finally
            {
                other.Dispose();
                await other.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }, requestExit: () => exitRequests++);
    }

    /// <summary>Neither the logical configuration directory nor its symbolic link aliases can be used as backup targets. This has no effect on the file extension.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportRejectsPersonalConfigurationDirectoryAndSymbolicAliases(bool useAlias)
    {
        await WithSettingsAsync(async (context, coordinator, window, dialogs, outputDirectory) =>
        {
            await context.PreferencesStore.SaveAsync(context.Preferences);
            var formalPath = Path.Combine(context.PreferencesStore.DirectoryPath, "preferences.json");
            var before = await File.ReadAllBytesAsync(formalPath);
            var destination = formalPath;
            var alias = Path.Combine(outputDirectory, "settings-alias");
            if (useAlias)
            {
                Directory.CreateSymbolicLink(alias, context.PreferencesStore.DirectoryPath);
                destination = Path.Combine(alias, "preferences.json");
            }
            try
            {
                dialogs.Inner.SavePath = destination;
                UiTestActions.Click(window, "ExportUserSettingsButton");
                var error = await UiTestActions.WaitForMessageBoxAsync(window, coordinator.TransferCompletion);
                Assert.False(window.ViewModel.HasError);
                UiTestActions.Click(error, "MessageBoxOkButton");
                await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
                var current = await File.ReadAllBytesAsync(formalPath);
                Assert.Equal(1, dialogs.Inner.SaveCount);
                Assert.Equal(before, current);
            }
            finally
            {
                if (useAlias)
                {
                    Directory.Delete(alias);
                }
            }
        });
    }

    /// <summary>Close the settings and cancel the selector. The path that is returned later will neither export files nor create import previews.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingWindowIgnoresLatePickerResult(bool importing)
    {
        await WithSettingsAsync(async (_, coordinator, window, dialogs, outputDirectory) =>
        {
            var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (importing)
            {
                dialogs.Inner.PendingSelection = pending;
            }
            else
            {
                dialogs.Inner.PendingSaveSelection = pending;
            }
            var path = Path.Combine(outputDirectory, "late.aegisettings");
            UiTestActions.Click(window, importing ? "ImportUserSettingsButton" : "ExportUserSettingsButton");
            window.Close();
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(coordinator.Window);
            pending.TrySetResult(path);
            Dispatcher.UIThread.RunJobs();
            Assert.False(File.Exists(path));
            Assert.False(window.ViewModel.Transfer.HasPreview);
        });
    }

    /// <summary>Closing and restarting the system will automatically cancel the confirmation process. If you wait a little longer, no exit will be required, and all registered settings will be retained for future use.</summary>
    [AvaloniaFact]
    public async Task ClosingWindowIgnoresLateRestartConfirmation()
    {
        var exitRequests = 0;
        await WithSettingsAsync(async (context, coordinator, window, dialogs, outputDirectory) =>
        {
            var path = Path.Combine(outputDirectory, "restore.aegisettings");
            await UserSettingsBundleStore.SaveAsync(new(), path);
            dialogs.Inner.OpenPath = path;
            dialogs.PendingRestart = new(TaskCreationOptions.RunContinuationsAsynchronously);
            UiTestActions.Click(window, "ImportUserSettingsButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            UiTestActions.Click(window, "StageSettingsRestoreButton");
            await dialogs.RestartShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
            window.Close();
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            dialogs.PendingRestart.TrySetResult(true);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, exitRequests);
            Assert.True(context.SettingsRestore.HasPending);
        }, requestExit: () => exitRequests++);
    }

    /// <summary>When the local directory is not retained, requests from other platforms are rejected. The import process is allowed to proceed, but no registration is performed for recovery purposes.</summary>
    [AvaloniaFact]
    public async Task ForeignWorkspacePathRequiresKeepingLocalDirectory()
    {
        await WithSettingsAsync(async (context, coordinator, window, dialogs, outputDirectory) =>
        {
            var foreign = OperatingSystem.IsWindows() ? "/home/example/Workspace" : "C:\\Users\\Example\\Workspace";
            var bundle = new UserSettingsBundle
            {
                Preferences = context.Preferences with
                {
                    Projects = context.Preferences.Projects with { WorkspaceRoot = foreign }
                }
            };
            var path = Path.Combine(outputDirectory, "foreign.aegisettings");
            await UserSettingsBundleStore.SaveAsync(bundle, path);
            dialogs.Inner.OpenPath = path;
            UiTestActions.Click(window, "ImportUserSettingsButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            UiTestActions.Find<CheckBox>(window, "KeepWorkspaceRootToggle").IsChecked = false;
            UiTestActions.Click(window, "StageSettingsRestoreButton");
            var error = await UiTestActions.WaitForMessageBoxAsync(window, coordinator.TransferCompletion);
            Assert.False(window.ViewModel.HasError);
            UiTestActions.Click(error, "MessageBoxOkButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(window.ViewModel.Transfer.HasPreview);
            Assert.False(context.SettingsRestore.HasPending);

            UiTestActions.Find<CheckBox>(window, "KeepWorkspaceRootToggle").IsChecked = true;
            UiTestActions.Click(window, "StageSettingsRestoreButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(context.SettingsRestore.HasPending);
            Assert.False(window.ViewModel.HasError);
        });
    }

    private static async Task WithSettingsAsync(
        Func<DesktopApplicationContext, SettingsWindowCoordinator, SettingsWindow, TransferSettingsDialogStub, string, Task> test,
        Func<WorkspaceLayoutFile>? captureLayout = null, Action? requestExit = null)
    {
        using var environment = new UiTestEnvironment();
        var outputDirectory = environment.DirectoryPath + "-settings-export";
        Directory.CreateDirectory(outputDirectory);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var dialogs = new TransferSettingsDialogStub();
        using var coordinator = new SettingsWindowCoordinator(context, _ => dialogs, captureLayout, requestExit);
        var owner = new Window();
        try
        {
            owner.Show();
            await coordinator.OpenAsync(owner, page: SettingsPage.TRANSFER);
            await test(context, coordinator, coordinator.Window!, dialogs, outputDirectory);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            owner.Close();
            Directory.Delete(outputDirectory, true);
        }
    }

    private static WorkspaceLayoutFile CreateLayout()
    {
        return new() { Presets = [new("user-live", "Live layout", false, WorkspaceLayoutPresets.Standard)] };
    }

    private static void WriteLegacySettingsFile(string path, UserSettingsBundle settings, int version)
    {
        var files = UserSettingsBundleStore.SerializeFiles(settings);
        files.Add("subtitle-styles.aegistyles", "ignored style document"u8.ToArray());
        files.Add("effect-scripts.json", [0xFF]);
        files.Add("manifest.json", System.Text.Encoding.UTF8.GetBytes($"{{\"version\":{version}}}"));
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in files)
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(bytes);
        }
    }

    private static void CaptureTransfer(SettingsWindow window, string state)
    {
        window.Width = 860;
        window.Height = 580;
        foreach (var (language, theme) in new[] { ("en-US", ThemeVariant.Light), ("zh-CN", ThemeVariant.Dark) })
        {
            Localization.SetLanguage(language);
            window.RequestedThemeVariant = theme;
            UiTestCapture.CaptureExportPanel(window, $"settings-transfer-{state}-{language}");
        }
    }
}
