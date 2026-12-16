using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Displays model metadata and per-recording verification scores.</summary>
public sealed partial class VoiceModelDetailsWindow : Window, IWindowTitleBarHost
{
    private readonly WindowTitleBar titleBar;
    private IWindowChrome? chrome;

    /// <summary>Creates a model details dialog for the XAML designer.</summary>
    public VoiceModelDetailsWindow() : this(null)
    {
    }

    internal VoiceModelDetailsWindow(VoiceModelRow? model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        titleBar = this.FindControl<WindowTitleBar>("VoiceModelDetailsTitleBar")!;
        chrome = WindowChrome.Attach(this, titleBar);
    }

    WindowTitleBar IWindowTitleBarHost.TitleBar => titleBar;
    void IWindowTitleBarHost.ReleaseStandaloneChrome() => ReleaseChrome();

    private void OnClose(object? sender, RoutedEventArgs args) => Close();

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        ReleaseChrome();
        base.OnClosed(e);
    }

    private void ReleaseChrome()
    {
        chrome?.Dispose();
        chrome = null;
    }
}
