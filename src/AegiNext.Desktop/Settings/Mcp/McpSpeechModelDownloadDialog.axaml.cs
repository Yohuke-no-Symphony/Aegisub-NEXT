using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Windowing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Manages installed and available offline transcription models.</summary>
public sealed partial class McpSpeechModelDownloadDialog : Window, IWindowTitleBarHost
{
    private const int INSTALLED_TAB_INDEX = 0;
    private const int AVAILABLE_TAB_INDEX = 1;
    private readonly McpSpeechModelSettingsViewModel? model;
    private readonly WindowTitleBar titleBar;
    private readonly TabControl tabs;
    private readonly TextBlock revealError;
    private readonly Func<DirectoryInfo, Task<bool>> openDirectory;
    private readonly IDisposable revealLabelBinding;
    private IWindowChrome? chrome;
    private bool pickingImportFile;
    private bool confirmingUninstall;
    private bool closed;

    /// <summary>Creates the XAML design host.</summary>
    public McpSpeechModelDownloadDialog() : this(null)
    {
    }

    internal McpSpeechModelDownloadDialog(McpSpeechModelSettingsViewModel? model, Func<DirectoryInfo, Task<bool>>? openDirectory = null)
    {
        this.model = model;
        this.openDirectory = openDirectory ?? (directory => Launcher.LaunchDirectoryInfoAsync(directory));
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        titleBar = this.FindControl<WindowTitleBar>("McpSpeechDownloadTitleBar")!;
        tabs = this.FindControl<TabControl>("McpSpeechModelTabs")!;
        revealError = this.FindControl<TextBlock>("McpSpeechRevealError")!;
        var reveal = this.FindControl<Button>("McpSpeechRevealModelDirectory")!;
        var revealLabel = OperatingSystem.IsMacOS() ? "Settings.McpSpeechRevealInFinder"
            : OperatingSystem.IsWindows() ? "Settings.McpSpeechRevealInExplorer" : "Settings.McpSpeechRevealInFileManager";
        revealLabelBinding = reveal.Bind(ContentControl.ContentProperty, Localization.Observe(revealLabel).ToBinding());
        tabs.SelectedIndex = model?.HasInstalledModels == true ? INSTALLED_TAB_INDEX : AVAILABLE_TAB_INDEX;
        chrome = WindowChrome.Attach(this, titleBar);
        Closed += OnClosed;
    }

    WindowTitleBar IWindowTitleBarHost.TitleBar => titleBar;

    void IWindowTitleBarHost.ReleaseStandaloneChrome() => ReleaseChrome();

    private async void OnDownload(object? sender, RoutedEventArgs e)
    {
        if (!pickingImportFile && model is not null && await model.DownloadAsync() && !closed)
        {
            tabs.SelectedIndex = INSTALLED_TAB_INDEX;
        }
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (pickingImportFile || model is not { CanPrepareDownload: true } || StorageProvider is not { CanOpen: true } storage)
        {
            return;
        }

        pickingImportFile = true;
        try
        {
            var files = await storage.OpenFilePickerAsync(new()
            {
                Title = Localization.Get("Settings.McpSpeechImport"),
                AllowMultiple = false,
                FileTypeFilter = [new(Localization.Get("Settings.McpSpeechFile")) { Patterns = ["*.bin"] }]
            });
            using var file = files.FirstOrDefault();
            if (closed || file is null)
            {
                return;
            }

            var path = file.TryGetLocalPath() ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
            if (await model.ImportAsync(path) && !closed)
            {
                tabs.SelectedIndex = INSTALLED_TAB_INDEX;
            }
        }
        catch (Exception exception)
        {
            if (!closed)
            {
                model.ShowImportError(exception);
            }
        }
        finally
        {
            pickingImportFile = false;
        }
    }

    private async void OnRevealModelDirectory(object? sender, RoutedEventArgs e)
    {
        if (closed || model is null || sender is not Button { IsEnabled: true } button)
        {
            return;
        }

        button.IsEnabled = false;
        revealError.IsVisible = false;
        bool opened;
        try
        {
            opened = await openDirectory(Directory.CreateDirectory(model.ModelDirectoryPath));
        }
        catch (Exception)
        {
            opened = false;
        }

        if (!closed)
        {
            revealError.IsVisible = !opened;
            button.IsEnabled = true;
        }
    }

    private async void OnUninstall(object? sender, RoutedEventArgs e)
    {
        if (closed || confirmingUninstall || model is null ||
            sender is not Button { CommandParameter: McpSpeechModelChoice choice } ||
            !model.UninstallCommand.CanExecute(choice))
        {
            return;
        }

        confirmingUninstall = true;
        try
        {
            var confirmation = new McpSpeechModelUninstallDialog(choice.DisplayName) { RequestedThemeVariant = ActualThemeVariant };
            if (await confirmation.ShowDialog<bool>(this) && !closed && model.UninstallCommand.CanExecute(choice))
            {
                await model.UninstallCommand.ExecuteAsync(choice);
            }
        }
        finally
        {
            confirmingUninstall = false;
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        closed = true;
        Closed -= OnClosed;
        revealLabelBinding.Dispose();
        model?.CloseDownloadDialog();
        ReleaseChrome();
    }

    private void ReleaseChrome()
    {
        chrome?.Dispose();
        chrome = null;
    }
}
