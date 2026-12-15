using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Editing;

/// <summary>The template edits the received plain-text measurement results. If there are resource-related failures, diagnostic messages will be returned instead.</summary>
public sealed record SubtitlePositionMeasurement(SubtitlePosition? Position,
    LayerPositionDraftGeometry? Geometry, string? Error = null);
