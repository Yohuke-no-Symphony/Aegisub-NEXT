using AegiNext.Media.Decoding;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Media;

/// <summary>The stable identity of the decoding options, as well as the display name of the current language.</summary>
public sealed class VideoDecodeModeChoice(VideoDecodeMode mode) : ObservableObject
{
    private string label = string.Empty;

    public VideoDecodeMode Mode { get; } = mode;
    public string Label => label;

    internal void UpdateLabel(string value)
    {
        SetProperty(ref label, value, nameof(Label));
    }
}
