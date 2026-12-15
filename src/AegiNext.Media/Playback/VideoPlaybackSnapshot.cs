using AegiNext.Core.Timing;

namespace AegiNext.Media.Playback;

/// <summary>
/// An immutable session snapshot; the position comes from a monotonic clock, and the displayed time retains the original frame time of actual delivery.
/// </summary>
public sealed record VideoPlaybackSnapshot(
    VideoPlaybackState State,
    long Generation,
    MediaTime Position,
    MediaTime? DisplayTime,
    Exception? Error,
    int PreparationPendingCount = 0,
    long PreparationPendingBytes = 0);
