namespace AegiNext.Media.Decoding;

/// <summary>The current native decoding module reports the version and capabilities of the shared media core.</summary>
public sealed record MediaCoreInfo(uint Version, uint Capabilities);
