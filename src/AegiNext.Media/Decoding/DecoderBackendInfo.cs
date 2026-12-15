namespace AegiNext.Media.Decoding;

/// <summary>
/// The native decoding library has been verified, and the actual running library version is also confirmed.
/// </summary>
public sealed record DecoderBackendInfo(string ReleaseVersion, Version AvFormatVersion, Version AvCodecVersion, Version AvUtilVersion);
