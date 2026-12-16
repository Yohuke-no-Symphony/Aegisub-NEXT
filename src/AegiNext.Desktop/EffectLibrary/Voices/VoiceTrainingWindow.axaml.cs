using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Allows the user to select recordings and inspect an application-owned training task.</summary>
public sealed partial class VoiceTrainingWindow : Window, IWindowTitleBarHost
{
    private readonly WindowTitleBar titleBar;
    private IWindowChrome? chrome;

    /// <summary>Creates a training dialog for the XAML designer.</summary>
    public VoiceTrainingWindow() : this(null)
    {
    }

    internal VoiceTrainingWindow(VoiceTrainingViewModel? model)
    {
        model?.PrepareDialog();
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
        titleBar = this.FindControl<WindowTitleBar>("VoiceTrainingTitleBar")!;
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
