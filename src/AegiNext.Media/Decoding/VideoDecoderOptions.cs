namespace AegiNext.Media.Decoding;

/// <summary>Immutable decoding options; the automatic mode only allows rollback before the first frame is delivered.</summary>
public sealed record VideoDecoderOptions
{
    public VideoDecodeMode Mode { get; init; } = VideoDecodeMode.Auto;

    public VideoDecodeWorkload Workload { get; init; } = VideoDecodeWorkload.Interactive;
}
