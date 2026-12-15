using AegiNext.Core.Timing;

namespace AegiNext.Export;

/// <summary>Rendered frames, project time, and stages; the total duration is unknown when Fraction is empty.</summary>
public sealed record VideoExportProgress(ulong FrameCount, MediaTime Position, double? Fraction, string Stage, string? Encoder = null);
