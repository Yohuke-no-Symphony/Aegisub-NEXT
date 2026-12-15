using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Appearance;

/// <summary>The compiled view for the binding on the appearance page.</summary>
public sealed partial class AppearanceSettingsView : UserControl
{
    /// <summary>First, isolate the parent context, and then load the compiled bindings for the appearance page.</summary>
    public AppearanceSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}
