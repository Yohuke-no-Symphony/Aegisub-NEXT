using AegiNext.Core.Timing;

namespace AegiNext.Media.Analysis;

/// <summary>Indicates the time range for a completed project's cache construction for a single audio.</summary>
public sealed record AudioAnalysisProgress(MediaTime Processed, MediaTime Duration, bool IsComplete);
