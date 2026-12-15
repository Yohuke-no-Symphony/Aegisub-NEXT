using AegiNext.Core.Projects;
using SkiaSharp;

namespace AegiNext.Rendering.Projects;

/// <summary>The project snapshot shared with the synthesizer for layout measurement; both Position.Offset and Bounds are in canvas units, and no ink is used, so logical backoff boundaries apply.</summary>
public sealed record SubtitlePlacementMeasurement(SubtitlePosition Position, SKRect Bounds, bool HasInk);
