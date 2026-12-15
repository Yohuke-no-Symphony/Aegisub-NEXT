using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Timeline;

/// <summary>Edits timeline display preferences shared with the appearance model.</summary>
public sealed partial class TimelineSettingsView : UserControl
{
    /// <summary>Isolates the page bindings from the settings window during initialization.</summary>
    public TimelineSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}
