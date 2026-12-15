using AegiNext.Export;

namespace AegiNext.Desktop.Editing;

/// <summary>The stable identity of the output container, along with its standard format name.</summary>
public sealed class VideoContainerChoice(VideoContainerFormat container)
{
    public VideoContainerFormat Container { get; } = container;

    public string Label { get; } = container switch
    {
        VideoContainerFormat.MP4 => "MP4 (.mp4)",
        VideoContainerFormat.MKV => "MKV (.mkv)",
        VideoContainerFormat.WEBM => "WebM (.webm)",
        _ => throw new ArgumentOutOfRangeException(nameof(container))
    };
}
