using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Markdown.Avalonia;

namespace AegiNext.Desktop.Updates;

/// <summary>Displays a non-modal window for instructions and update results for GitHub.</summary>
public sealed class UpdateCheckWindow : Window, IWindowTitleBarHost
{
    private IWindowChrome? chrome;

    /// <summary>Create a XAML design host that does not perform any checks.</summary>
    public UpdateCheckWindow() : this(new(new(UpdateCheckStatus.UP_TO_DATE, ApplicationVersion.Current),
        UpdateChannel.INCLUDE_PRERELEASE, () => Task.CompletedTask, _ => Task.FromResult(false)))
    {
    }

    internal UpdateCheckWindow(UpdateCheckViewModel viewModel)
    {
        ViewModel = viewModel;
        AvaloniaXamlLoader.Load(this);
        TitleBar = this.FindControl<WindowTitleBar>("UpdateTitleBar")!;
        this.FindControl<MarkdownScrollViewer>("ReleaseNotesViewer")!.Plugins = new()
        {
            HyperlinkCommand = viewModel.OpenLinkCommand
        };
        DataContext = viewModel;
        viewModel.PresentLinkFailure = ShowLinkFailureAsync;
        chrome = WindowChrome.Attach(this, TitleBar);
        Closed += OnClosed;
    }

    internal UpdateCheckViewModel ViewModel { get; }
    internal WindowTitleBar TitleBar { get; }
    WindowTitleBar IWindowTitleBarHost.TitleBar => TitleBar;

    void IWindowTitleBarHost.ReleaseStandaloneChrome() => ReleaseChrome();

    private void ReleaseChrome()
    {
        chrome?.Dispose();
        chrome = null;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private Task ShowLinkFailureAsync(string key) => !IsVisible ? Task.CompletedTask : ShowMessageBox.Common(new()
    {
        Owner = this,
        TitleProvider = () => Localization.Get("Updates.Title"),
        MessageProvider = () => Localization.Get(key),
        IconKind = MessageBoxIcon.ERROR
    });

    private void OnClosed(object? sender, EventArgs e)
    {
        Closed -= OnClosed;
        ReleaseChrome();
        ViewModel.PresentLinkFailure = null;
        ViewModel.Dispose();
    }
}
