using System.Text.Json.Serialization;

namespace AegiNext.Application.Workspace;

/// <summary>Timeline navigation in logical units independent of device density.</summary>
public sealed record WorkspaceTimelineViewport(double StartSeconds, double PixelsPerSecond, double VerticalOffset)
{
    [JsonIgnore]
    internal bool IsValid =>
        double.IsFinite(StartSeconds) && StartSeconds >= 0 &&
        double.IsFinite(PixelsPerSecond) && PixelsPerSecond > 0 &&
        double.IsFinite(VerticalOffset) && VerticalOffset >= 0;
}
