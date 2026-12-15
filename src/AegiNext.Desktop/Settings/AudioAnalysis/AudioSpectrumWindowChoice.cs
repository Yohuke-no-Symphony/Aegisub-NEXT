using AegiNext.Desktop.I18n;
using AegiNext.Media.Analysis;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.AudioAnalysis;

/// <summary>Map the stable window function identifiers to the names displayed on the settings page.</summary>
public sealed class AudioSpectrumWindowChoice(AudioSpectrumWindow window) : ObservableObject
{
    public AudioSpectrumWindow Window { get; } = window;
    public string Label => Localization.Get("Settings.AudioWindow" + Window);

    /// <summary>Updated the window function labels; retained the stability indicators.</summary>
    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Label));
    }
}
