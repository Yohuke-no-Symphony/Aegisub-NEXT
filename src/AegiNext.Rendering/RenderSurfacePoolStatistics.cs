namespace AegiNext.Rendering;

/// <summary>Temporary F16 surface-level accumulated allocations, reuse, releases, and currently idle reserved memory; active leases are not counted towards the reserved budget.</summary>
public readonly record struct RenderSurfacePoolStatistics(long Allocations, long Reuses, long ReleasedSurfaces,
    long RetainedBytes, int RetainedSurfaces, int ActiveLeases, int PeakActiveLeases, long MaximumRetainedBytes);
