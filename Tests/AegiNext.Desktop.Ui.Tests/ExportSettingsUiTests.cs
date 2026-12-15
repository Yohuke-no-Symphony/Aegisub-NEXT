using AegiNext.Application;
using AegiNext.Application.Presets;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using AegiNext.Export;
using AegiNext.Export.Presets;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify encoding preset editing, library transfers, and draft isolation.</summary>
public sealed class ExportSettingsUiTests
{
    /// <summary>The preset editor disables the GPU that is not supported on the current platform. Loading, refreshing, and exiting do not overwrite the original preset.</summary>
    [AvaloniaTheory]
    [InlineData(VideoCodec.Vp9, VideoRateControlMode.VBR)]
    [InlineData(VideoCodec.Vp9, VideoRateControlMode.CBR)]
    [InlineData(VideoCodec.Av1, VideoRateControlMode.VBR)]
    [InlineData(VideoCodec.Av1, VideoRateControlMode.CBR)]
    public async Task HardwarePresetUsesPlatformToggleWithoutImplicitPersistence(VideoCodec codec, VideoRateControlMode mode)
    {
        var settings = VideoExportCapabilities.CreateDefaultSettings(codec) with
        {
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = mode,
            VideoBitrate = 12345000
        };
        var original = new VideoExportPreset(Guid.NewGuid(), "Windows GPU", settings);
        await WithLibraryAsync(async (context, _, window, _, _) =>
        {
            var path = context.EffectLibrary.ManifestPath;
            var bytes = await File.ReadAllBytesAsync(path);
            var model = window.ViewModel.ExportPresets;
            var toggle = UiTestActions.Find<CheckBox>(window, "HardwareEncoderToggle");
            var supported = OperatingSystem.IsWindows();

            Assert.Equal(supported, toggle.IsEnabled);
            Assert.Equal(supported, toggle.IsChecked);
            Assert.Equal(supported, model.UseHardwareEncoder);
            Assert.Equal(1, UiTestActions.Find<ComboBox>(window, "QualityModeCombo").SelectedIndex);
            Assert.Equal(mode == VideoRateControlMode.CBR ? 1 : 0,
                UiTestActions.Find<ComboBox>(window, "BitrateModeCombo").SelectedIndex);
            Assert.Equal("12.345", UiTestActions.Find<NumericDraftInput>(window, "VideoBitrateInput").RawText);
            Assert.False(model.IsDirty);
            model.RefreshLanguage();
            model.UpdatePresets(context.ExportPresetLibrary.Snapshot.Presets);
            Dispatcher.UIThread.RunJobs();

            Assert.False(model.IsDirty);
            Assert.True(await model.SavePendingAsync());
            Assert.Equal(original, Assert.Single(context.ExportPresetLibrary.Snapshot.Presets));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            Assert.False(window.ViewModel.HasError);
        }, original);
    }

    /// <summary>The editor allows you to rename and save parameters using real controls, maintaining the preset identity without creating additional copies.</summary>
    [AvaloniaFact]
    public async Task EditingAndRenamingPresetPersistsCompleteConfigurationWithOriginalId()
    {
        var original = new VideoExportPreset(Guid.NewGuid(), "Original", new());
        await WithLibraryAsync(async (context, coordinator, window, _, _) =>
        {
            UiTestActions.SetText(UiTestActions.Find<TextBox>(window, "ExportPresetNameInput"), "Renamed 字幕");
            UiTestActions.Find<NumericDraftInput>(window, "QualityInput").RawText = "17";
            UiTestActions.Find<ComboBox>(window, "CodecCombo").SelectedIndex = 2;
            UiTestActions.Find<ComboBox>(window, "SpeedCombo").SelectedIndex = 0;
            UiTestActions.Find<CheckBox>(window, "HardwareEncoderToggle").IsChecked = true;
            UiTestActions.Find<ComboBox>(window, "BitrateModeCombo").SelectedIndex = 1;
            UiTestActions.Find<NumericDraftInput>(window, "VideoBitrateInput").RawText = "12.345678";
            UiTestActions.Find<ComboBox>(window, "AudioModeCombo").SelectedIndex = 1;
            UiTestActions.Find<NumericDraftInput>(window, "AudioBitrateInput").RawText = "256";
            Dispatcher.UIThread.RunJobs();

            UiTestActions.Click(window, "SaveExportPresetButton");
            await window.ViewModel.ExportPresets.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            await coordinator.ExportCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            var saved = Assert.Single(context.ExportPresetLibrary.Snapshot.Presets);
            Assert.Equal(original.Id, saved.Id);
            Assert.Equal("Renamed 字幕", saved.Name);
            Assert.Equal(CreateSettings() with { Preset = "veryslow" }, saved.Settings);
            using var reloaded = new EffectLibraryRepository(context.EffectLibrary.DirectoryPath);
            await reloaded.LoadAsync();
            Assert.Equal(saved, Assert.Single(reloaded.Snapshot.ExportPresets.Presets));
            Assert.False(window.ViewModel.ExportPresets.IsDirty);
            Assert.Equal(saved.Id, window.ViewModel.ExportPresets.SelectedPreset?.Id);
            Assert.False(window.ViewModel.HasError);
            UiTestCapture.CaptureExportPanel(window, "library-edited-preset");
        }, original);
    }

    /// <summary>For multiple file imports, only one complete set is committed. Damaged files will keep the entire batch in its original state.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultipleFileImportIsAtomicAndPreservesAllParameters(bool corruptSecondFile)
    {
        var existing = new VideoExportPreset(Guid.NewGuid(), "Existing", new());
        await WithLibraryAsync(async (context, coordinator, window, dialogs, directory) =>
        {
            var first = new VideoExportPreset(Guid.NewGuid(), "Hardware", CreateSettings());
            var second = new VideoExportPreset(Guid.NewGuid(), "Software", new()
            {
                Codec = VideoCodec.H264, Quality = 0, VideoBitrate = 199999999,
                Preset = "ultrafast", AudioMode = AudioExportMode.None, AudioBitrate = 512000
            });
            var firstPath = Path.Combine(directory, "first.aegiexports");
            var secondPath = Path.Combine(directory, "second.aegiexports");
            await VideoExportPresetStore.SaveAsync(new() { Presets = [first] }, firstPath);
            if (corruptSecondFile)
            {
                await File.WriteAllTextAsync(secondPath, "{broken");
            }
            else
            {
                await VideoExportPresetStore.SaveAsync(new() { Presets = [second] }, secondPath);
            }
            dialogs.Inner.OpenPaths = [firstPath, secondPath];
            var before = context.EffectLibrary.Snapshot;
            var libraryPath = context.EffectLibrary.ManifestPath;
            var bytes = await File.ReadAllBytesAsync(libraryPath);

            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            UiTestActions.Click(window, "ImportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            var transfer = window.ViewModel.Transfer;
            Assert.Equal(EffectLibraryPage.TRANSFER, window.CurrentPage);
            Assert.Equal(1, dialogs.InputRequests);
            Assert.Contains("*.aegiexports", dialogs.Inner.OpenFilesPatterns!);
            Assert.Same(before, context.EffectLibrary.Snapshot);
            Assert.Equal(bytes, await File.ReadAllBytesAsync(libraryPath));
            Assert.Single(window.ViewModel.ExportPresets.ExportPresets);
            Assert.False(window.ViewModel.ExportPresets.IsBusy);
            if (corruptSecondFile)
            {
                Assert.False(transfer.HasPreview);
                Assert.NotNull(transfer.Error);
                Assert.Equal("EffectLibrary.Transfer", Assert.Single(dialogs.Inner.Errors).TitleKey);
                return;
            }

            Assert.Null(transfer.Error);
            Assert.Equal(new[] { first.Name, second.Name }, transfer.Rows.Select(row => row.Name));
            Assert.All(transfer.Rows, row =>
            {
                Assert.Equal(EffectLibraryItemKind.EXPORT_PRESET, row.Row.Kind);
                Assert.Equal(EffectLibraryImportDecision.IMPORT, row.Decision);
            });

            UiTestActions.Click(window, "CommitEffectLibraryImportButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            var expected = new[] { existing, first, second };
            Assert.False(transfer.HasPreview);
            Assert.Null(transfer.Error);
            Assert.Empty(dialogs.Inner.Errors);
            Assert.Equal(expected, context.ExportPresetLibrary.Snapshot.Presets);
            Assert.Equal(expected, window.ViewModel.ExportPresets.ExportPresets);
            using var reloaded = new EffectLibraryRepository(context.EffectLibrary.DirectoryPath);
            await reloaded.LoadAsync();
            Assert.Equal(expected, reloaded.Snapshot.ExportPresets.Presets);
        }, existing);
    }

    /// <summary>The toolbar opens the shared export selection tree with the complete saved library and leaves the current draft intact.</summary>
    [AvaloniaFact]
    public async Task ToolbarExportOpensSharedResourcePickerWithSavedPresets()
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "First", new());
        var second = new VideoExportPreset(Guid.NewGuid(), "Second", CreateSettings());
        await WithLibraryAsync(async (context, coordinator, window, dialogs, _) =>
        {
            var snapshot = context.EffectLibrary.Snapshot;
            var model = window.ViewModel.ExportPresets;
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            model.Name = "Unsaved name";

            UiTestActions.Click(window, "ExportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(1, dialogs.Inner.ExportDialogRequests);
            Assert.Same(snapshot, dialogs.Inner.ExportDialogSnapshot);
            Assert.Equal(new[] { first, second }, snapshot.ExportPresets.Presets);
            Assert.Equal(0, dialogs.Inner.SaveCount);
            Assert.Equal(0, dialogs.Inner.PresetConfirmationRequests);
            Assert.Same(snapshot, context.EffectLibrary.Snapshot);
            Assert.Equal("Unsaved name", model.Name);
            Assert.True(model.IsDirty);
        }, first, second);
    }

    /// <summary>Only the presets checked in the shared dialog enter the package, using the snapshot from before the file picker opened.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackageExportUsesDialogSelectionAndFrozenPresets(bool multiple)
    {
        var presets = Enumerable.Range(1, 3).Select(index =>
            new VideoExportPreset(Guid.NewGuid(), $"Preset {index}", CreateSettings() with { VideoBitrate = index * 4000000 }))
            .ToArray();
        await WithLibraryAsync(async (context, coordinator, window, dialogs, directory) =>
        {
            var model = window.ViewModel.ExportPresets;
            Assert.True(await model.SelectPresetsAsync(presets[1].Id, [presets[1].Id, presets[2].Id]));
            Assert.Equal(2, UiTestActions.Find<ListBox>(window, "ExportPresetList").Selection.SelectedItems.Count);
            Assert.False(UiTestActions.Find<StackPanel>(window, "ExportPresetEditor").IsEffectivelyEnabled);
            var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialogs.PendingOutput = pending;
            var output = Path.Combine(directory, "presets.aegilibrary");
            VideoExportPreset[] selected = multiple ? [presets[0], presets[2]] : [presets[0]];
            SelectPresetsForExport(dialogs, EffectLibraryExportFormat.PACKAGE, selected);
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            UiTestActions.Click(window, "ExportEffectLibraryButton");
            var completion = coordinator.TransferCompletion;
            try
            {
                await dialogs.OutputShown.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(window.ViewModel.Transfer.IsBusy);
                Assert.False(UiTestActions.Find<Button>(window, "ExportEffectLibraryButton").IsEffectivelyEnabled);
                var changed = presets[0] with { Name = "Changed after picker", Settings = presets[0].Settings with { VideoBitrate = 24000000 } };
                await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(changed));
                pending.TrySetResult(output);
                await completion.WaitAsync(TimeSpan.FromSeconds(5));

                var exported = await EffectLibraryPackageStore.LoadAsync(output);
                Assert.Equal(selected, exported.ExportPresets.Presets.ToArray());
                Assert.Equal(changed, context.ExportPresetLibrary.Snapshot.Presets.Single(value => value.Id == changed.Id));
                Assert.Equal(1, dialogs.Inner.ExportDialogRequests);
                Assert.Equal(1, dialogs.Inner.SaveCount);
                Assert.Equal(".aegilibrary", dialogs.Inner.SaveExtension);
                Assert.Equal(0, dialogs.Inner.FolderRequests);
                Assert.False(window.ViewModel.Transfer.IsBusy);
            }
            finally
            {
                pending.TrySetResult(null);
                await completion;
            }
        }, presets);
    }

    [AvaloniaFact]
    public async Task IndependentExportWritesOneFilePerCheckedPresetAndReopensThemInTheImportPreview()
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "First", new() { Quality = 18 });
        var second = new VideoExportPreset(Guid.NewGuid(), "Second", new() { Quality = 24 });
        var omitted = new VideoExportPreset(Guid.NewGuid(), "Omitted", new());
        await WithLibraryAsync(async (_, coordinator, window, dialogs, directory) =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(directory, "output")).FullName;
            dialogs.Inner.FolderPath = folder;
            SelectPresetsForExport(dialogs, EffectLibraryExportFormat.INDEPENDENT, first, second);
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            UiTestActions.Click(window, "ExportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(1, dialogs.Inner.FolderRequests);
            Assert.Equal(0, dialogs.Inner.SaveCount);
            var files = Directory.GetFiles(folder, "*.aegiexports");
            Assert.Equal(2, files.Length);
            var libraries = await Task.WhenAll(files.Select(path => VideoExportPresetStore.LoadAsync(path)));
            Assert.Equal(new[] { first, second }, libraries.Select(library => Assert.Single(library.Presets)).OrderBy(preset => preset.Name));

            dialogs.Inner.OpenPaths = files;
            UiTestActions.Click(window, "ImportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, window.ViewModel.Transfer.Rows.Count);
            Assert.All(window.ViewModel.Transfer.Rows, row => Assert.Equal(EffectLibraryImportDecision.SKIP, row.Decision));
            Assert.Empty(dialogs.Inner.Errors);
        }, first, omitted, second);
    }

    /// <summary>Cancel the batch export without writing to the file, without changing the database, and without discarding unsaved edits.</summary>
    [AvaloniaFact]
    public async Task CancelledExportKeepsUnsavedEditorAndPersonalLibrary()
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), "Saved", CreateSettings());
        await WithLibraryAsync(async (context, coordinator, window, dialogs, directory) =>
        {
            var snapshot = context.ExportPresetLibrary.Snapshot;
            var model = window.ViewModel.ExportPresets;
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            model.Name = "Unsaved name";
            model.VideoBitrateText = "7e-";
            SelectPresetsForExport(dialogs, EffectLibraryExportFormat.INDEPENDENT, saved);
            dialogs.Inner.SavePath = null;

            UiTestActions.Click(window, "ExportEffectLibraryButton");
            await coordinator.TransferCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Same(snapshot, context.ExportPresetLibrary.Snapshot);
            Assert.Empty(Directory.GetFiles(directory, "*.aegiexports"));
            Assert.Empty(dialogs.Inner.Errors);
            Assert.Equal("Unsaved name", model.Name);
            Assert.Equal("7e-", model.VideoBitrateText);
            Assert.True(model.IsDirty);
            Assert.Equal(0, dialogs.Inner.PresetConfirmationRequests);
            Assert.Equal(1, dialogs.Inner.SaveCount);
        }, saved);
    }

    /// <summary>After explicitly deleting the preset being modified, the local draft will be cleared. The deleted items will not be restored upon subsequent refreshes.</summary>
    [AvaloniaFact]
    public async Task DeletingEditedPresetClearsDraftAndDoesNotRestoreDeletedIdentity()
    {
        var deleting = new VideoExportPreset(Guid.NewGuid(), "Deleting", new());
        var remaining = new VideoExportPreset(Guid.NewGuid(), "Remaining", CreateSettings());
        await WithLibraryAsync(async (context, coordinator, window, _, _) =>
        {
            window.ViewModel.ExportPresets.Name = "Unsaved deletion draft";
            UiTestActions.Find<NumericDraftInput>(window, "QualityInput").RawText = "7e-";

            Assert.True(window.ViewModel.ExportPresets.DeleteCommand.CanExecute(null));
            window.ViewModel.ExportPresets.DeleteCommand.Execute(null);
            await coordinator.ExportCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(remaining, Assert.Single(context.ExportPresetLibrary.Snapshot.Presets));
            Assert.Null(window.ViewModel.ExportPresets.Draft);
            Assert.False(window.ViewModel.ExportPresets.IsDirty);
            Assert.False(window.ViewModel.ExportPresets.SaveCommand.CanExecute(null));
            var changed = remaining with { Name = "Remaining changed" };
            await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(changed));
            Assert.NotEqual(deleting.Id, window.ViewModel.ExportPresets.Draft?.Id);
            Assert.DoesNotContain(context.ExportPresetLibrary.Snapshot.Presets, value => value.Id == deleting.Id);
            Assert.False(window.ViewModel.ExportPresets.IsDirty);
        }, deleting, remaining);
    }

    /// <summary>Disable the settings to cancel the old selector. Late results will not be written to files, and the window will be reopened without any contamination.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosingPendingPickerCannotMutateReopenedLibrary(bool export)
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), "Saved", new());
        await WithLibraryAsync(async (context, coordinator, window, dialogs, directory) =>
        {
            var input = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var output = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialogs.PendingInput = input;
            dialogs.PendingOutput = output;
            var snapshot = context.ExportPresetLibrary.Snapshot;
            var lateOutput = Path.Combine(directory, "late-output.aegiexports");
            var importPath = Path.Combine(directory, "late-input.aegiexports");
            await VideoExportPresetStore.SaveAsync(new() { Presets = [new(Guid.NewGuid(), "Late import", CreateSettings())] }, importPath);
            Assert.True(await window.ViewModel.SelectPageAsync(EffectLibraryPage.TRANSFER));
            if (export)
            {
                SelectPresetsForExport(dialogs, EffectLibraryExportFormat.INDEPENDENT, saved);
                UiTestActions.Click(window, "ExportEffectLibraryButton");
            }
            else
            {
                UiTestActions.Click(window, "ImportEffectLibraryButton");
            }
            var completion = coordinator.TransferCompletion;
            try
            {
                await (export ? dialogs.OutputShown.Task : dialogs.InputShown.Task).WaitAsync(TimeSpan.FromSeconds(5));
                var owner = Assert.IsType<Window>(window.Owner);
                window.Close();
                await window.CloseCompletion.WaitAsync(TimeSpan.FromSeconds(5));
                await completion.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Null(coordinator.Window);
                Assert.False(window.IsVisible);
                await coordinator.OpenAsync(owner, page: EffectLibraryPage.EXPORT_PRESETS);
                var reopened = Assert.IsType<EffectLibraryWindow>(coordinator.Window);
                Assert.NotSame(window, reopened);
                reopened.ViewModel.ExportPresets.Name = "New window draft";
                input.TrySetResult([importPath]);
                output.TrySetResult(lateOutput);
                Dispatcher.UIThread.RunJobs();

                Assert.Same(snapshot, context.ExportPresetLibrary.Snapshot);
                Assert.False(File.Exists(lateOutput));
                Assert.Equal("New window draft", reopened.ViewModel.ExportPresets.Name);
                Assert.False(reopened.ViewModel.ExportPresets.IsBusy);
                Assert.Equal(saved.Id, Assert.Single(reopened.ViewModel.ExportPresets.ExportPresets).Id);
            }
            finally
            {
                input.TrySetResult([]);
                output.TrySetResult(null);
                await completion;
            }
        }, saved);
    }

    /// <summary>Set the navigation to follow the rendered video export rules for saving, discarding, or canceling, and only write to the library when saving.</summary>
    [AvaloniaTheory]
    [InlineData(0, true, true)]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    public async Task NavigationHonorsDirtyExportPresetDecision(int decision, bool leaves, bool saves)
    {
        var saved = new VideoExportPreset(Guid.NewGuid(), "Saved", new());
        await WithLibraryAsync(async (context, _, window, dialogs, _) =>
        {
            dialogs.Inner.PresetChoice = decision;
            UiTestActions.SetText(UiTestActions.Find<TextBox>(window, "ExportPresetNameInput"), "Edited name");
            UiTestActions.Find<NumericDraftInput>(window, "QualityInput").RawText = "29";

            UiTestActions.SelectEffectLibraryPage(window, EffectLibraryPage.STYLES);
            await window.ViewModel.NavigationCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(leaves ? EffectLibraryPage.STYLES : EffectLibraryPage.EXPORT_PRESETS, window.CurrentPage);
            Assert.Equal(window.CurrentPage, UiTestActions.Find<ListBox>(window, "Navigation").SelectedValue);
            Assert.Equal(1, dialogs.Inner.PresetConfirmationRequests);
            var persisted = Assert.Single(context.ExportPresetLibrary.Snapshot.Presets);
            Assert.Equal(saved.Id, persisted.Id);
            Assert.Equal(saves ? "Edited name" : "Saved", persisted.Name);
            Assert.Equal(saves ? 29 : 20, persisted.Settings.Quality);
            Assert.Equal(!leaves, window.ViewModel.ExportPresets.IsDirty);
            Assert.True(window.ViewModel.IsNavigationAvailable);
        }, saved);
    }

    /// <summary>Close the coordinator to cancel the draft dialog that has not been decided yet. The decision to save the late drafts does not affect the new window.</summary>
    [AvaloniaFact]
    public async Task DisposingLibraryCancelsPendingDirtyDecisionWithoutSaving()
    {
        var first = new VideoExportPreset(Guid.NewGuid(), "First", new());
        var second = new VideoExportPreset(Guid.NewGuid(), "Second", CreateSettings());
        await WithLibraryAsync(async (context, coordinator, window, dialogs, _) =>
        {
            var snapshot = context.ExportPresetLibrary.Snapshot;
            var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialogs.Inner.PendingPresetDecision = pending;
            window.ViewModel.ExportPresets.Name = "Old window draft";
            var switching = window.ViewModel.ExportPresets.SelectPresetsAsync(second.Id, [second.Id]);
            try
            {
                Assert.Equal(1, dialogs.Inner.PresetConfirmationRequests);
                Assert.False(switching.IsCompleted);
                var owner = Assert.IsType<Window>(window.Owner);
                coordinator.Dispose();
                Assert.False(await switching.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.False(pending.Task.IsCompleted);
                using var reopenedCoordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
                try
                {
                    await reopenedCoordinator.OpenAsync(owner, page: EffectLibraryPage.EXPORT_PRESETS);
                    var reopened = reopenedCoordinator.Window!;
                    reopened.ViewModel.ExportPresets.Name = "New window draft";
                    pending.TrySetResult(0);
                    Dispatcher.UIThread.RunJobs();

                    Assert.Same(snapshot, context.ExportPresetLibrary.Snapshot);
                    Assert.Equal("New window draft", reopened.ViewModel.ExportPresets.Name);
                    Assert.True(window.ViewModel.ExportPresets.SelectionCompletion.IsCompletedSuccessfully);
                    Assert.False(window.IsVisible);
                }
                finally
                {
                    reopenedCoordinator.Dispose();
                    await reopenedCoordinator.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
                }
            }
            finally
            {
                pending.TrySetResult(2);
                await switching;
            }
        }, first, second);
    }

    /// <summary>The captured workbench configuration does not commit subtitle or effect drafts. Saving the preset also does not change the project and history.</summary>
    [AvaloniaFact]
    public async Task CapturingWorkspaceSettingsDoesNotCommitProjectDraftsOrUndo()
    {
        using var environment = new UiTestEnvironment();
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        var line = new SubtitleLine { Text = "ab", End = new(2) };
        var editor = new ProjectEditor(new()
        {
            Subtitles = [line],
            Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
        });
        var dialogs = new ExportSettingsDialogStub();
        await using var session = new WorkbenchSession(dialogs, dispatch: DispatchImmediately, editor: editor,
            applicationContext: context);
        await session.Styles.Completion;
        session.SelectCue(line.Id);
        session.Details.EditText(0, 1, "甲");
        session.ViewModel.Effects.PositionXText = "7e-";
        var settings = CreateSettings();
        session.ViewModel.Export.ApplySettings(settings);
        var document = editor.Snapshot;
        var owner = new Window();
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        try
        {
            owner.Show();
            await coordinator.OpenAsync(owner, session, EffectLibraryPage.EXPORT_PRESETS);
            var window = coordinator.Window!;
            UiTestActions.Click(window, "CaptureExportSettingsButton");
            await window.ViewModel.ExportPresets.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(settings, window.ViewModel.ExportPresets.CaptureSettings(true));
            Assert.True(window.ViewModel.ExportPresets.IsDirty);
            Assert.Empty(context.ExportPresetLibrary.Snapshot.Presets);
            UiTestActions.SetText(UiTestActions.Find<TextBox>(window, "ExportPresetNameInput"), "Captured daily");
            UiTestActions.Click(window, "SaveExportPresetButton");
            await window.ViewModel.ExportPresets.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(settings, Assert.Single(context.ExportPresetLibrary.Snapshot.Presets).Settings);
            Assert.Equal(settings, session.ViewModel.Export.CaptureSettings(true));
            Assert.Same(document, editor.Snapshot);
            Assert.Equal("ab", document.Subtitles[0].Text);
            Assert.Equal("甲b", session.Details.Line!.Text);
            Assert.Equal("7e-", session.ViewModel.Effects.PositionXText);
            Assert.False(editor.HasUnsavedChanges);
            Assert.False(editor.CanUndo);
            Assert.False(editor.CanRedo);
        }
        finally
        {
            coordinator.Dispose();
            await Task.WhenAll(coordinator.TransferCompletion, coordinator.DisposalCompletion).WaitAsync(TimeSpan.FromSeconds(5));
            owner.Close();
        }
    }

    private static void SelectPresetsForExport(ExportSettingsDialogStub dialogs, EffectLibraryExportFormat format,
        params VideoExportPreset[] selected)
    {
        dialogs.Inner.ExportDialogHandler = async (snapshot, export, token) =>
        {
            await using var picker = new EffectLibraryExportDialogViewModel(snapshot,
                (request, exportToken) => export(request, dialogs, exportToken), token);
            Assert.Equal(0, picker.SelectedCount);
            foreach (var preset in selected)
            {
                picker.Roots.SelectMany(root => root.Children).Single(node => node.ExportPreset == preset).IsChecked = true;
            }
            picker.SelectedFormat = format;
            await picker.ExportSelectedCommand.ExecuteAsync(null);
            Assert.Null(picker.Error);
            return picker.WasExported;
        };
    }

    private static async Task WithLibraryAsync(
        Func<DesktopApplicationContext, EffectLibraryWindowCoordinator, EffectLibraryWindow, ExportSettingsDialogStub, string, Task> test,
        params VideoExportPreset[] presets)
    {
        using var environment = new UiTestEnvironment();
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        foreach (var preset in presets)
        {
            await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(preset));
        }
        var dialogs = new ExportSettingsDialogStub();
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        try
        {
            owner.Show();
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.EXPORT_PRESETS);
            await test(context, coordinator, coordinator.Window!, dialogs, environment.DirectoryPath);
        }
        finally
        {
            coordinator.Dispose();
            await Task.WhenAll(coordinator.TransferCompletion, coordinator.DisposalCompletion).WaitAsync(TimeSpan.FromSeconds(5));
            owner.Close();
        }
    }

    private static VideoExportSettings CreateSettings()
    {
        return new()
        {
            Codec = VideoCodec.Hevc,
            Container = VideoContainerFormat.MP4,
            EncodingMode = VideoEncodingMode.HARDWARE,
            RateControlMode = VideoRateControlMode.CBR,
            Preset = "slower",
            Quality = 17,
            VideoBitrate = 12345678,
            AudioMode = AudioExportMode.Aac,
            AudioBitrate = 256000
        };
    }

    private static Task DispatchImmediately(Action action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        action();
        return Task.CompletedTask;
    }
}
