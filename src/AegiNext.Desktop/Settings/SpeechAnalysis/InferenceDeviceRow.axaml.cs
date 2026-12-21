using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Displays a per-engine device preference and unavailable choices.</summary>
public sealed partial class InferenceDeviceRow : UserControl
{
    /// <summary>Loads the shared device selector.</summary>
    public InferenceDeviceRow()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
