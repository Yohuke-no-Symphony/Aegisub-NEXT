using System.Text.Json;
using AegiNext.Core.Media;

namespace AegiNext.Media.Probing;

/// <summary>
/// Snapshot at the stream level for local media; does not indicate that all frames have been scanned or that HDR has been verified as complete.
/// </summary>
public sealed record MediaProbeReport(string SourcePath, MediaAssetInfo Asset,
    FfprobeToolIdentity Tool, string Diagnostics)
{
    /// <summary>Optional source media metadata snapshot, including the original fields and nested values reported by FFprobe.</summary>
    public JsonElement? SourceMetadata { get; init; }
}
