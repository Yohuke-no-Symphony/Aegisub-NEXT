using AegiNext.Core.Timing;

namespace AegiNext.Media.Playback;

/// <summary>
/// The time and boundaries of precise positioning have been determined; no additional frames are included in the result.
/// </summary>
public sealed record VideoSeekResult(
    MediaTime RequestedTime,
    MediaTime? SelectedTime,
    MediaTime? NextFrameTime,
    long Generation,
    bool IsBeforeFirst,
    bool ReachedEnd);
