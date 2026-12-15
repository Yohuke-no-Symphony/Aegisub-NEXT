using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Colors;

/// <summary>These are color schemes with stable identities. The language update only involves updating the displayed text.</summary>
public sealed class AudioGraphPaletteChoice(int index) : ObservableObject
{
    private string label = string.Empty;

    public int Index { get; } = index;
    public string Label
    {
        get => label;
        internal set => SetProperty(ref label, value);
    }
}
