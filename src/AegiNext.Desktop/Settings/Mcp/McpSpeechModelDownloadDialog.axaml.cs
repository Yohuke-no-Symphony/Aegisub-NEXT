using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Downloads or imports a model for offline speech transcription.</summary>
public sealed partial class McpSpeechModelDownloadDialog : Window, IWindowTitleBarHost
{
    private const int INSTALLED_TAB_INDEX = 0;
    private const int AVAILABLE_TAB_INDEX = 1;
    private readonly McpSpeechModelSettingsViewModel? model;
    private readonly WindowTitleBar titleBar;
    private readonly TabControl tabs;
    private IWindowChrome? chrome;
    private bool pickingImportFile;
    private bool closed;

    /// <summary>Creates the XAML design host.</summary>
    public McpSpeechModelDownloadDialog() : this(null)
    {
    }

    internal McpSpeechModelDownloadDialog(McpSpeechModelSettingsViewModel? model)
    {
        this.model = model;
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        titleBar = this.FindControl<WindowTitleBar>("McpSpeechDownloadTitleBar")!;
        tabs = this.FindControl<TabControl>("McpSpeechModelTabs")!;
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

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnClosed(object? sender, EventArgs e)
    {
        closed = true;
        Closed -= OnClosed;
        model?.CloseDownloadDialog();
        ReleaseChrome();
    }

    private void ReleaseChrome()
    {
        chrome?.Dispose();
        chrome = null;
    }
}
