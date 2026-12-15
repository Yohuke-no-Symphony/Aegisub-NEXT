using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Colors;

/// <summary>Independent color-binding pages, responsible only for inputting and compiling bindings.</summary>
public sealed partial class ColorsSettingsView : UserControl
{
    /// <summary>Isolate the parent settings window context before loading the compiled binding.</summary>
    public ColorsSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}
