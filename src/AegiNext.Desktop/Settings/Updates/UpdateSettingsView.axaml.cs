using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Updates;

/// <summary>Using compiled bindings allows for automatic updates to channel settings.</summary>
public sealed partial class UpdateSettingsView : UserControl
{
    /// <summary>Isolate the parent context and load the update settings page.</summary>
    public UpdateSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}
