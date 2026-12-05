namespace AegiNext.Preview.Benchmarks;

internal sealed record PlaybackCanvasSample(string Pts, string Path, int Width, int Height, long Timestamp,
    double ElapsedMs, string? AudioClockQuality, string? AudioBackend, double? AudioMinusFramePtsMs);
