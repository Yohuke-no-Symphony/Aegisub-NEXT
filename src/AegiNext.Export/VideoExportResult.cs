using AegiNext.Media.Decoding;

namespace AegiNext.Export;

/// <summary>The atomic commit path and number of frames.</summary>
public sealed record VideoExportResult(string OutputPath, ulong Frames, string? Encoder = null,
    VideoDecodeSessionInfo? Decoder = null, VideoExportColor? OutputColor = null,
    VideoRateControlInfo? RateControl = null)
{
    /// <summary>The actual output size and edge filling are verified through native and final media detection.</summary>
    public VideoExportGeometry? OutputGeometry { get; init; }
}
