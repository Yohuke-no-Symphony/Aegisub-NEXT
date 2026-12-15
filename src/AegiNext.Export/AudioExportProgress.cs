using AegiNext.Core.Timing;

namespace AegiNext.Export;

/// <summary>The position of the audio track processing, the optional completion ratio, and the current stage.</summary>
public sealed record AudioExportProgress(MediaTime Position, double? Fraction, string Stage);
