using AegiNext.Desktop.Settings.Transfer;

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

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void TransferPreviewMarksOnlyOlderBundlesAsContainingIgnoredResources(int version, bool ignored)
    {
        var model = new UserSettingsTransferViewModel();
        model.SetPreview("settings.aegisettings", 2, version: version);
        Assert.Equal(ignored, model.HasIgnoredLegacyMaterials);
        model.ClearPreview();
        Assert.False(model.HasIgnoredLegacyMaterials);
    }
}
