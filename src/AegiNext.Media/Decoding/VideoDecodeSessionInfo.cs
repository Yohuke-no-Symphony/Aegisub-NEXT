namespace AegiNext.Media.Decoding;

/// <summary>Snapshot of the actual backend, reasons for backtracking, and cumulative phase duration during decoding.</summary>
public sealed record VideoDecodeSessionInfo(VideoDecodeMode RequestedMode, VideoDecoderBackend ActiveBackend,
    bool HardwareConfirmed, string FallbackReason, ulong Generation, ulong DeliveredFrames,
    ulong DecodeNanoseconds = 0, ulong DownloadNanoseconds = 0);
