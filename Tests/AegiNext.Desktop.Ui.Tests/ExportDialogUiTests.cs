using System.Reflection;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the lifecycle of the native dialog adapter and error window used in the rendered video export.</summary>
public sealed class ExportDialogUiTests
{
    /// <summary>The save adapter passes the default directory, file name, and format to the system selector.</summary>
    [AvaloniaTheory]
    [InlineData(".mp4", true)]
    [InlineData(".mkv", true)]
    [InlineData(".mp4", false)]
    public async Task SavePickerReceivesSuggestedDirectoryAndContainerOptions(string extension, bool suggestDirectory)
    {
        await using var context = new MainWindowTestContext();
        var directory = Path.Combine(context.Session.ProjectDirectory, "output");
        Directory.CreateDirectory(directory);
        var folder = await context.Window.StorageProvider.TryGetFolderFromPathAsync(directory);
        using var storageFolder = Assert.IsAssignableFrom<IStorageFolder>(folder);
        var storage = DispatchProxy.Create<IStorageProvider, RecordingSaveStorageProvider>();
        var recorder = (RecordingSaveStorageProvider)(object)storage;
        recorder.Folder = folder;
        var dialogs = new WindowWorkbenchDialogService(context.Window, () => storage);
        const string FILE_NAME = "项目-20261009-120000";

        var selected = await dialogs.SaveFileAsync("Export", "Videos", ["*.mp4", "*.mkv"], extension,
            FILE_NAME + extension, suggestDirectory ? directory : null);

        Assert.Null(selected);
        var options = Assert.IsType<FilePickerSaveOptions>(recorder.Options);
        Assert.Equal(FILE_NAME, options.SuggestedFileName);
        Assert.Equal(extension.TrimStart('.'), options.DefaultExtension);
        Assert.True(options.ShowOverwritePrompt);
        Assert.Equal<string>(["*.mp4", "*.mkv"], Assert.Single(options.FileTypeChoices!).Patterns);
        if (suggestDirectory)
        {
            Assert.Equal(directory, recorder.RequestedFolderPath!.LocalPath.TrimEnd(Path.DirectorySeparatorChar));
            Assert.Same(folder, options.SuggestedStartLocation);
        }
        else
        {
            Assert.Null(recorder.RequestedFolderPath);
            Assert.Null(options.SuggestedStartLocation);
        }
    }

    /// <summary>The error dialog box remains available for copying. You can switch the language at any time, and the window will be released after confirmation.</summary>
    [AvaloniaFact]
    public async Task ErrorDialogShowsReasonRefreshesLanguageAndClosesOnConfirmation()
    {
        await using var context = new MainWindowTestContext();
        var service = new WindowWorkbenchDialogService(context.Window, registerWindow: context.WindowRegistry.RegisterAuxiliary);
        var reason = "Encoder unavailable 中文\n" + new string('x', 1200);
        var operation = service.ShowErrorAsync("Workbench.ExportFailed", reason);
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            var details = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxDetail");
            Assert.Equal(reason, details.Text);
            details.SelectAll();
            details.Copy();
            var clipboard = Assert.IsAssignableFrom<IClipboard>(dialog.Clipboard);
            Assert.Equal(reason, await clipboard.TryGetTextAsync());
            Assert.False(operation.IsCompleted);
            Assert.Equal(Localization.Get("Workbench.ExportFailed"), dialog.Title);
            Localization.SetLanguage("zh-CN");
            Assert.Equal("压制失败", dialog.Title);
            Assert.Equal(Localization.Get("Workbench.Confirm"), UiTestActions.Find<Button>(dialog, "MessageBoxOkButton").Content);
            Assert.Equal(Localization.Get("Workbench.ErrorDetailsLogged"),
                UiTestActions.Find<TextBlock>(dialog, "MessageBoxFooter").Text);

            UiTestActions.Click(dialog, "MessageBoxOkButton");
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(dialog.IsVisible);
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
            var closedTitle = dialog.Title;
            Localization.SetLanguage("en-US");
            Assert.Equal(closedTitle, dialog.Title);
        }
        finally
        {
            dialog.Close();
        }
    }

    /// <summary>The project lifecycle has canceled the automatic window closure; pre-requested closures do not create windows.</summary>
    [AvaloniaFact]
    public async Task CancellationClosesErrorDialogAndPrecancelledRequestDoesNotOpenOne()
    {
        await using var context = new MainWindowTestContext();
        using var cancellation = new CancellationTokenSource();
        var service = new WindowWorkbenchDialogService(context.Window, registerWindow: context.WindowRegistry.RegisterAuxiliary);
        var operation = service.ShowErrorAsync("Workbench.ExportFailed", "Failure", cancellation.Token);
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            await cancellation.CancelAsync();
            Dispatcher.UIThread.RunJobs();
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(dialog.IsVisible);
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.ShowErrorAsync("Workbench.ExportFailed", "Failure", cancellation.Token));
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        }
        finally
        {
            dialog.Close();
        }
    }

    /// <summary>Both the escape process and window closing have been successfully completed. No pop-ups will be displayed anymore.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ErrorDialogCanBeDismissedWithEscapeOrWindowClose(bool escape)
    {
        await using var context = new MainWindowTestContext();
        var service = new WindowWorkbenchDialogService(context.Window);
        var operation = service.ShowErrorAsync("Workbench.ExportFailed", "Failure");
        var dialog = Assert.Single(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        try
        {
            if (escape)
            {
                dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            }
            else
            {
                dialog.Close();
            }
            await operation.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(context.Window.OwnedWindows.OfType<CommonMessageBox>());
        }
        finally
        {
            dialog.Close();
        }
    }
}
