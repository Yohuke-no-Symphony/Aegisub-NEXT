using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Export.Presets;

namespace AegiNext.Desktop.Tests.Settings;

/// <summary>Verify that the operation status of the exchange page is set correctly, and that there are no drafts left in the protection state.</summary>
[Collection("Workspace session")]
public sealed class TransferSettingsTests
{
    /// <summary>Previews must be completed before registration can proceed. During busy periods, all exchange commands are disabled.</summary>
    [Fact]
    public void PreviewAndPendingStatesControlAvailableOperations()
    {
        var model = new UserSettingsTransferViewModel();
        Assert.True(model.KeepWorkspaceRoot);
        Assert.False(model.StageRestoreCommand.CanExecute(null));
        Assert.False(model.CancelPendingCommand.CanExecute(null));
        Assert.False(model.RestartCommand.CanExecute(null));

        model.SetPreview("settings.aegisettings", 4, 1);
        model.UpdatePending(true, true);
        Assert.True(model.StageRestoreCommand.CanExecute(null));
        Assert.True(model.CancelPendingCommand.CanExecute(null));
        Assert.True(model.RestartCommand.CanExecute(null));

        model.IsBusy = true;
        Assert.False(model.ExportCommand.CanExecute(null));
        Assert.False(model.ImportCommand.CanExecute(null));
        Assert.False(model.StageRestoreCommand.CanExecute(null));
        Assert.False(model.CancelPendingCommand.CanExecute(null));
        Assert.False(model.RestartCommand.CanExecute(null));
        model.IsBusy = false;
        model.ClearPreview();
        model.UpdatePending(false, true);
        Assert.True(model.ExportCommand.CanExecute(null));
        Assert.False(model.StageRestoreCommand.CanExecute(null));
        Assert.False(model.RestartCommand.CanExecute(null));
    }

    /// <summary>Language refresh and the restoration of the status of other windows are performed while keeping the selected files and local directories intact.</summary>
    [Fact]
    public void PresentationRefreshPreservesImportPreviewAndWorkspaceChoice()
    {
        var model = new UserSettingsTransferViewModel();
        model.SetPreview("个人设置.aegisettings", 4, 1, version: 1);
        model.KeepWorkspaceRoot = false;
        model.RefreshLanguage();
        model.UpdatePending(true, false);

        Assert.True(model.HasPreview);
        Assert.Equal("个人设置.aegisettings", model.FileName);
        Assert.False(model.KeepWorkspaceRoot);
        Assert.True(model.HasIgnoredLegacyMaterials);
        Assert.True(model.HasPending);
        Assert.False(model.RestartCommand.CanExecute(null));
    }

    /// <summary>After separating the effect library, the draft of the rendered video export can still be canceled and moved to the settings page.</summary>
    [Fact]
    public async Task TransferNavigationRetainsExistingTemplateLeaveGuard()
    {
        Assert.Equal((int)SettingsPage.EXPORT_PRESETS + 1, (int)SettingsPage.TRANSFER);
        var model = new SettingsWindowViewModel(new());
        var preset = new VideoExportPreset(Guid.NewGuid(), "Saved", new());
        model.ExportPresets.UpdatePresets([preset]);
        model.ExportPresets.SaveDraftAsync = _ => Task.FromResult(true);
        model.ExportPresets.ConfirmLeaveAsync = () => Task.FromResult(2);
        Assert.True(await model.SelectPageAsync(SettingsPage.EXPORT_PRESETS));
        model.ExportPresets.Name = "Unsaved name";

        Assert.False(await model.SelectPageAsync(SettingsPage.TRANSFER));
        Assert.Equal(SettingsPage.EXPORT_PRESETS, model.CurrentPage);
        Assert.Equal("Unsaved name", model.ExportPresets.Name);
        Assert.True(model.ExportPresets.IsDirty);
        model.ExportPresets.ConfirmLeaveAsync = () => Task.FromResult(1);
        Assert.True(await model.SelectPageAsync(SettingsPage.TRANSFER));
        Assert.True(model.IsTransferVisible);
        Assert.False(model.ExportPresets.IsDirty);
    }
}
