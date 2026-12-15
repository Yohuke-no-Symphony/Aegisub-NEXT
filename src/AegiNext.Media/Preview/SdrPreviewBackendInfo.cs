namespace AegiNext.Media.Preview;

/// <summary>
/// The actual compiled and running version of the backend after SDR transformation.
/// </summary>
public sealed record SdrPreviewBackendInfo(string CompiledVersion, string RuntimeVersion);
