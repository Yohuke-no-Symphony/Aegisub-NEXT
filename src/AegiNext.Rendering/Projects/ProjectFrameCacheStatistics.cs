namespace AegiNext.Rendering.Projects;

/// <summary>The cumulative workload of the project cache and the timing of optional stages.</summary>
public readonly record struct ProjectFrameCacheStatistics(ulong Evaluations, ulong Redraws, ulong Copies,
    ulong CopiedBytes, double EvaluateMilliseconds, double DrawMilliseconds, double CopyMilliseconds);
