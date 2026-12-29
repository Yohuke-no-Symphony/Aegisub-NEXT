using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Hosts the shared catalog and the native dialogs used to manage local speech model files.</summary>
public sealed partial class SpeechModelManagerWindow : Window, IWindowTitleBarHost
{
    private readonly SpeechModelManagerViewModel? model;
    private readonly WindowTitleBar titleBar;
    private readonly Func<DirectoryInfo, Task<bool>> openDirectory;
    private IWindowChrome? chrome;
    private bool pickingImport;
    private bool confirmingChange;
    private bool revealingDirectory;
    private bool preparingClose;
    private bool closed;

    /// <summary>Creates the XAML design host.</summary>
    public SpeechModelManagerWindow() : this(null)
    {
    }

    internal SpeechModelManagerWindow(SpeechModelManagerViewModel? model, Func<DirectoryInfo, Task<bool>>? openDirectory = null)
    {
        this.model = model;
        this.openDirectory = openDirectory ?? (directory => Launcher.LaunchDirectoryInfoAsync(directory));
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        titleBar = this.FindControl<WindowTitleBar>("SpeechModelManagerTitleBar")!;
        if (model is not null)
        {
            model.PresentOperationError = ShowErrorAsync;
        }
        chrome = WindowChrome.Attach(this, titleBar);
    }

    WindowTitleBar IWindowTitleBarHost.TitleBar => titleBar;
    void IWindowTitleBarHost.ReleaseStandaloneChrome() => ReleaseChrome();

    private async void OnDownload(object? sender, RoutedEventArgs e)
    {
        if (!pickingImport && model is not null && await model.DownloadAsync() && !closed)
        {
            model.SelectInstalledTab();
        }
    }

    private async void OnInstallEncoder(object? sender, RoutedEventArgs e)
    {
        if (closed || confirmingChange || pickingImport || model is null ||
            sender is not Button { CommandParameter: SpeechModelEntry item } || model.EncoderFor(item) is not { } package)
        {
            return;
        }

        confirmingChange = true;
        try
        {
            var result = await ShowMessageBox.Common(new()
            {
                Owner = this,
                TitleProvider = () => Localization.Get("Settings.McpSpeechInstallEncoder"),
                MessageProvider = () => Localization.Format("Settings.McpSpeechInstallEncoderPrompt",
                    item.Name, package.FileName, FileSizeFormatter.Format(package.ByteLength)),
                DetailProvider = () => package.Source.AbsoluteUri,
                OkButtonTextProvider = () => Localization.Get("Settings.McpSpeechDownload"),
                IconKind = MessageBoxIcon.WARN,
                DefaultAction = MessageBoxAction.CANCEL,
                ShowCancel = true
            });
            if (result.IsConfirmed && !closed)
            {
                await model.InstallEncoderAsync(item, package);
            }
        }
        finally
        {
            confirmingChange = false;
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (closed || pickingImport || model is not { CanImport: true } || StorageProvider is not { CanOpen: true } storage)
        {
            return;
        }

        var target = model.SelectedModel;
        var isWhisper = model.SelectedCategory.IsWhisper;
        var multiple = target?.Speaker?.Files.Count > 1;
        pickingImport = true;
        IReadOnlyList<IStorageFile>? files = null;
        try
        {
            files = await storage.OpenFilePickerAsync(new()
            {
                Title = Localization.Get(isWhisper ? "Settings.McpSpeechImport"
                    : target?.Speaker?.Kind == SpeakerModelKind.OVERLAP ? "Settings.SpeakerModelsImportSond"
                    : multiple ? "Settings.SpeakerModelsImportPair" : "Settings.SpeakerModelsImportOne"),
                AllowMultiple = multiple,
                FileTypeFilter =
                [
                    new(Localization.Get(isWhisper ? "Settings.McpSpeechFile" : "Settings.SpeechModelOnnx"))
                    {
                        Patterns = isWhisper ? ["*.bin"] : ["*.onnx"]
                    }
                ]
            });
            if (!closed && files.Count > 0)
            {
                var paths = files.Select(file => file.TryGetLocalPath()
                    ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"))).ToArray();
                if (await model.ImportAsync(target, paths) && !closed)
                {
                    model.SelectInstalledTab();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!closed)
            {
                await model.ShowImportErrorAsync(exception);
            }
        }
        finally
        {
            if (files is not null)
            {
                foreach (var file in files)
                {
                    file.Dispose();
                }
            }
            pickingImport = false;
        }
    }

    private async void OnActivate(object? sender, RoutedEventArgs e)
    {
        if (!closed && !confirmingChange && model is not null && sender is Button { CommandParameter: SpeechModelEntry item })
        {
            confirmingChange = true;
            try
            {
                var affected = model.AffectedRoles(item, removing: false);
                if (affected.Length > 0)
                {
                    var result = await ShowMessageBox.Common(new()
                    {
                        Owner = this,
                        TitleProvider = () => Localization.Get("Settings.SpeakerModelsActivate"),
                        MessageProvider = () => Localization.Format("Settings.VoiceSwitchWarning", item.Name),
                        DetailProvider = () => string.Join(Environment.NewLine, affected),
                        OkButtonTextProvider = () => Localization.Get("Settings.SpeakerModelsActivate"),
                        IconKind = MessageBoxIcon.WARN,
                        DefaultAction = MessageBoxAction.CANCEL,
                        ShowCancel = true
                    });
                    if (!result.IsConfirmed || closed)
                    {
                        return;
                    }
                }
                await model.ActivateAsync(item);
            }
            finally
            {
                confirmingChange = false;
            }
        }
    }

    private async void OnUninstall(object? sender, RoutedEventArgs e)
    {
        if (closed || confirmingChange || model is null ||
            sender is not Button { CommandParameter: SpeechModelEntry item } || !model.CanRemove(item))
        {
            return;
        }

        confirmingChange = true;
        try
        {
            var affected = model.AffectedRoles(item, removing: true);
            var (titleKey, promptKey) = item.Speaker is null
                ? ("Settings.McpSpeechUninstallTitle", "Settings.McpSpeechUninstallPrompt")
                : ("Settings.SpeakerModelsRemoveTitle", "Settings.SpeakerModelsRemovePrompt");
            var result = await ShowMessageBox.Common(new()
            {
                Owner = this,
                TitleProvider = () => Localization.Get(titleKey),
                MessageProvider = () => Localization.Format(promptKey, item.Name) + (affected.Length == 0
                    ? string.Empty : Environment.NewLine + Localization.Get("Settings.VoiceRemoveWarning")),
                DetailProvider = () => string.Join(Environment.NewLine, affected),
                OkButtonTextProvider = () => Localization.Get("Settings.McpSpeechUninstall"),
                IconKind = MessageBoxIcon.WARN,
                DefaultAction = MessageBoxAction.CANCEL,
                ShowCancel = true
            });
            if (result.IsConfirmed && !closed)
            {
                await model.RemoveAsync(item);
            }
        }
        finally
        {
            confirmingChange = false;
        }
    }

    private async void OnOpenModelDirectory(object? sender, RoutedEventArgs e)
    {
        if (closed || revealingDirectory || model is null || model.IsBusy)
        {
            return;
        }

        revealingDirectory = true;
        try
        {
            bool opened;
            try
            {
                opened = await openDirectory(Directory.CreateDirectory(model.DirectoryPath));
            }
            catch (Exception)
            {
                opened = false;
            }
            if (!opened)
            {
                await ShowErrorAsync(() => Localization.Get("Settings.McpSpeechRevealFailed"));
            }
        }
        finally
        {
            revealingDirectory = false;
        }
    }

    private Task ShowErrorAsync(string message) => ShowErrorAsync(() => message);

    private Task ShowErrorAsync(Func<string> message) => closed || !IsVisible ? Task.CompletedTask
        : ShowMessageBox.Common(new()
        {
            Owner = this,
            TitleProvider = () => Title ?? string.Empty,
            MessageProvider = message,
            IconKind = MessageBoxIcon.ERROR
        });

    private void OnCloseOrCancel(object? sender, RoutedEventArgs e)
    {
        if (model?.IsBusy == true)
        {
            model.Cancel();
        }
        else
        {
            Close();
        }
    }

    /// <inheritdoc />
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || model is not { IsBusy: true } || e.CloseReason == WindowCloseReason.OwnerWindowClosing)
        {
            return;
        }
        e.Cancel = true;
        if (!preparingClose)
        {
            _ = CloseAfterCancellationAsync(model);
        }
    }

    private async Task CloseAfterCancellationAsync(SpeechModelManagerViewModel models)
    {
        preparingClose = true;
        try
        {
            models.Cancel();
            await models.Completion;
            if (!closed)
            {
                Close();
            }
        }
        finally
        {
            preparingClose = false;
        }
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        if (model is not null)
        {
            model.PresentOperationError = null;
            model.CloseDialog();
        }
        ReleaseChrome();
        base.OnClosed(e);
    }

    private void ReleaseChrome()
    {
        chrome?.Dispose();
        chrome = null;
    }
}
