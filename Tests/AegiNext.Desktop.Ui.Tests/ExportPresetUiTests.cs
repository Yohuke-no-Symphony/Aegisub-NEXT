using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.Startup;
using AegiNext.Export;
using AegiNext.Export.Presets;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class ExportPresetUiTests
{
    [AvaloniaFact]
    public async Task EncodingPresetsAreSavedAndSelectedByNameAndNumberedCopy()
    {
        using var environment = new UiTestEnvironment();
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        using var coordinator = new EffectLibraryWindowCoordinator(context);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.EXPORT_PRESETS);
            var library = Assert.IsType<EffectLibraryWindow>(coordinator.Window);
            var model = library.ViewModel.ExportPresets;
            var list = UiTestActions.Find<ListBox>(library, "ExportPresetList");
            var name = "Daily encoding";

            await UiTestActions.AddLibraryEntryAsync(library, "AddExportPresetButton", $"  {name}  ");
            var saved = Assert.Single(context.ExportPresetLibrary.Snapshot.Presets);
            Assert.Equal(name, saved.Name);
            Assert.Equal(saved, list.SelectedItem);
            Assert.False(model.IsDirty);

            model.Name = "Unfinished edit";
            UiTestActions.Click(library, "AddExportPresetButton");
            var dialog = Assert.Single(library.OwnedWindows.OfType<InputStringMessageBox>());
            UiTestActions.Find<TextBox>(dialog, "MessageBoxStringInput").Text = "daily ENCODING";
            Assert.False(UiTestActions.Find<Button>(dialog, "MessageBoxOkButton").IsEffectivelyEnabled);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            await model.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(library.OwnedWindows);
            Assert.Equal("Unfinished edit", model.Name);
            Assert.Equal(saved, Assert.Single(context.ExportPresetLibrary.Snapshot.Presets));

            Assert.True(model.DuplicateCommand.CanExecute(null));
            model.DuplicateCommand.Execute(null);
            var unsaved = await UiTestActions.WaitForMessageBoxAsync(library, model.SelectionCompletion);
            UiTestActions.Click(unsaved, "MessageBoxThirdButton");
            await model.SelectionCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            var copy = Assert.IsType<VideoExportPreset>(list.SelectedItem);
            Assert.NotEqual(saved.Id, copy.Id);
            Assert.Equal(name + Localization.Format("Settings.NumberedCopySuffix", 1), copy.Name);
            Assert.Equal(saved.Settings, copy.Settings);
            Assert.Contains(copy, context.ExportPresetLibrary.Snapshot.Presets);
            Assert.False(model.IsDirty);

            coordinator.Close();
            await library.CloseCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.EXPORT_PRESETS);
            Assert.Contains(copy, coordinator.Window!.ViewModel.ExportPresets.ExportPresets);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            owner.Close();
        }
    }

    /// <summary>The rendered video export panel only applies the preset settings. Selecting a complete configuration does not generate any project-related issues.</summary>
    [AvaloniaFact]
    public async Task SelectingPresetAppliesCompleteConfigurationWithoutProjectChanges()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var first = new VideoExportPreset(Guid.NewGuid(), "CPU quality", new() { Quality = 26 });
        var second = new VideoExportPreset(Guid.NewGuid(), "CPU CBR", new()
        {
            Codec = VideoCodec.Hevc,
            RateControlMode = VideoRateControlMode.CBR,
            VideoBitrate = 10000000,
            Preset = "veryslow",
            AudioMode = AudioExportMode.Aac,
            AudioBitrate = 256000
        });
        await PublishAsync(context, first, second);
        var vm = context.Session.ViewModel.Export;
        var original = context.Editor.Snapshot;
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var combo = view.FindControl<ComboBox>("ExportPresetCombo")!;

        combo.SelectedItem = vm.Presets.Single(value => value.Id == second.Id);
        context.Flush();

        Assert.Equal(VideoExportCapabilities.ProjectPresetToCurrentPlatform(second.Settings), vm.CaptureSettings(true));
        Assert.Equal(0, UiTestActions.Find<ComboBox>(view, "SpeedCombo").SelectedIndex);
        Assert.True(UiTestActions.Find<NumericDraftInput>(view, "VideoBitrateInput").IsEffectivelyVisible);
        Assert.True(UiTestActions.Find<NumericDraftInput>(view, "AudioBitrateInput").IsEffectivelyVisible);
        Assert.Null(view.FindControl<TextBox>("ExportPresetNameInput"));
        Assert.Null(view.FindControl<Button>("SaveExportPresetButton"));
        combo.SelectedItem = vm.Presets.Single(value => value.Id == first.Id);
        context.Flush();
        Assert.Equal(VideoExportCapabilities.ProjectPresetToCurrentPlatform(first.Settings), vm.CaptureSettings(true));
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>Language and personal libraries are updated while keeping the selected identities and current unfinished parameters. No reapplication is required.</summary>
    [AvaloniaFact]
    public async Task LanguageAndLibraryRefreshPreserveSelectedPresetAndCurrentInvalidDraft()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var preset = new VideoExportPreset(Guid.NewGuid(), "Stable selection", new());
        await PublishAsync(context, preset);
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var vm = context.Session.ViewModel.Export;
        view.FindControl<ComboBox>("ExportPresetCombo")!.SelectedItem = vm.Presets[0];
        UiTestActions.Find<NumericDraftInput>(view, "QualityInput").RawText = "unfinished";

        Localization.SetLanguage("zh-CN");
        await PublishAsync(context, preset with { Name = "Renamed selection", Settings = new() { Quality = 30 } });
        context.Flush();

        Assert.Equal(preset.Id, vm.SelectedPreset!.Id);
        Assert.Equal("Renamed selection", vm.SelectedPreset.Name);
        Assert.Equal(vm.SelectedPreset, view.FindControl<ComboBox>("ExportPresetCombo")!.SelectedItem);
        Assert.Equal("unfinished", vm.QualityText);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>When the selected preset is deleted by another window, the selection will be cleared. The currently rendered video export remains unchanged.</summary>
    [AvaloniaFact]
    public async Task RemovingSelectedPresetRefreshesSelectorWithoutApplyingAnotherPreset()
    {
        await using var context = new ExportWorkspaceTestContext();
        await context.InitializeAsync();
        context.Layouts.Activate(WorkbenchPanelIds.EXPORT);
        context.Flush();
        var selected = new VideoExportPreset(Guid.NewGuid(), "Selected", new() { Quality = 26 });
        var remaining = new VideoExportPreset(Guid.NewGuid(), "Remaining", new() { Quality = 35 });
        await PublishAsync(context, selected, remaining);
        var view = context.Panels[WorkbenchPanelIds.EXPORT];
        var vm = context.Session.ViewModel.Export;
        view.FindControl<ComboBox>("ExportPresetCombo")!.SelectedItem = vm.Presets.Single(value => value.Id == selected.Id);
        vm.QualityText = "unfinished";
        var application = context.Session.ApplicationContext;

        await application.RunExportPresetOperationAsync(() => application.ExportPresetLibrary.RemoveAsync(selected.Id));
        context.Flush();

        Assert.Null(vm.SelectedPreset);
        Assert.Null(view.FindControl<ComboBox>("ExportPresetCombo")!.SelectedItem);
        Assert.Equal(remaining.Id, Assert.Single(vm.Presets).Id);
        Assert.Equal("unfinished", vm.QualityText);
        Assert.False(context.Editor.CanUndo);
    }

    private static async Task PublishAsync(ExportWorkspaceTestContext context, params VideoExportPreset[] presets)
    {
        var application = context.Session.ApplicationContext;
        foreach (var preset in presets)
        {
            await application.RunExportPresetOperationAsync(() => application.ExportPresetLibrary.UpsertAsync(preset));
        }
        context.Flush();
    }
}
