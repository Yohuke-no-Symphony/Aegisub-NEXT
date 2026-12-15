using AegiNext.Export;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Editing;

/// <summary>The encoding format ensures that identities are enumerated consistently, and their names can be displayed in a refreshed manner.</summary>
public sealed class VideoCodecChoice(VideoCodec codec) : ObservableObject
{
    private string label = string.Empty;

    public VideoCodec Codec { get; } = codec;
    public string Label => label;

    internal void UpdateLabel(string value)
    {
        SetProperty(ref label, value, nameof(Label));
    }
}
