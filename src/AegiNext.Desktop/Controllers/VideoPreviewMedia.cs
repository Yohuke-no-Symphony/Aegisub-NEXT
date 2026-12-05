using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Core.Media;

namespace AegiNext.Desktop.Controllers;

/// <summary>
/// 预览使用的明确视频轨与报告时间范围；未知范围不由帧率推算。
/// </summary>
public sealed record VideoPreviewMedia(int? VideoStreamIndex, MediaTime? Start, MediaTime? Duration, int? AudioStreamIndex = null,
    int? VideoWidth = null, int? VideoHeight = null, MediaRatio? FrameRate = null)
{
    public MediaTime? PlaybackOrigin { get; init; }
    public string? AudioCodecName { get; init; }
    internal MediaAssetInfo? SourceAsset { get; init; }
    internal JsonElement? SourceMetadata { get; init; }

    /// <summary>媒体没有可预览的视频流，仅以音频为参考；预览使用黑色占位画面。</summary>
    public bool IsAudioOnly => VideoStreamIndex is null;
}
