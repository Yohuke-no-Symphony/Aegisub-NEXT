using AegiNext.Desktop.Controls.Common;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Views;

/// <summary>Display the application icon, release information, and copyright licensing details.</summary>
public sealed partial class AboutWindow : Window
{
    /// <summary>Create a window that uses the metadata of the current assembly.</summary>
    public AboutWindow()
    {
        DataContext = new AboutViewModel();
        AvaloniaXamlLoader.Load(this);
    }

    internal WindowTitleBar TitleBar => this.FindControl<WindowTitleBar>("AboutTitleBar")!;

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
