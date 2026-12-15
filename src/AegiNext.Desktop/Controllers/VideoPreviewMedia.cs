using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Core.Media;

namespace AegiNext.Desktop.Controllers;

/// <summary>
/// Preview the specific video tracks and the time range for reporting. Unknown ranges cannot be determined based on the frame rate.
/// </summary>
public sealed record VideoPreviewMedia(int? VideoStreamIndex, MediaTime? Start, MediaTime? Duration, int? AudioStreamIndex = null,
    int? VideoWidth = null, int? VideoHeight = null, MediaRatio? FrameRate = null)
{
    public MediaTime? PlaybackOrigin { get; init; }
    public string? AudioCodecName { get; init; }
    internal MediaAssetInfo? SourceAsset { get; init; }
    internal JsonElement? SourceMetadata { get; init; }

    /// <summary>The media does not provide preview videos; it only offers audio references. The preview images are displayed in black color.</summary>
    public bool IsAudioOnly => VideoStreamIndex is null;
}
