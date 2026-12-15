using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.ColorTags;

/// <summary>List of personal color labels and their names, RGB draft input.</summary>
public sealed partial class SubtitleColorTagsSettingsView : UserControl
{
    /// <summary>Load the locally compiled binding after setting the isolation context page.</summary>
    public SubtitleColorTagsSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }
}
