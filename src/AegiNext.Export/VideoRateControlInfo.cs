namespace AegiNext.Export;

/// <summary>The effective bitrate settings and evidence strength confirmed by the native encoder; CQ also carries information about quality and target bitrate.</summary>
public sealed record VideoRateControlInfo(VideoRateControlMode Mode, int VideoBitrate, int Quality,
    VideoRateControlVerification Verification = VideoRateControlVerification.ConfiguredAndInitialized,
    int BitratePrecision = 1000);
