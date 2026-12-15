using AegiNext.Core.Timing;

namespace AegiNext.Export;

/// <summary>When the processed media time and stage are encapsulated; when the total duration is unknown, Fraction is empty.</summary>
public sealed record SubtitleMuxProgress(MediaTime Position, double? Fraction, string Stage);
