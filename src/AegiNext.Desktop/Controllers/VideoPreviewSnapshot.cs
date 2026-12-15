using AegiNext.Core.Timing;
using AegiNext.Media.Playback;
using AegiNext.Media.Decoding;

namespace AegiNext.Desktop.Controllers;

/// <summary>
/// The immutable state of the desktop preview; the media position remains in the original timeline, and the interface can display the relative time from the starting point.
/// The measurement only records the frames that have been successfully delivered under the current request identity. The time of presentation uses the same original media clock.
/// </summary>
public sealed record VideoPreviewSnapshot(string? FilePath, VideoPlaybackState State, bool IsOpening,
    MediaTime Position, MediaTime? Start, MediaTime? Duration, Exception? Error, long Epoch,
    MediaTime? PresentedFrameTime = null, MediaTime? PresentedAtPosition = null, long? PresentedGeneration = null,
    bool AudioAvailable = false, Exception? AudioError = null, float Volume = 1, bool IsMuted = false,
    VideoDecodeSessionInfo? DecodeSessionInfo = null, bool AudioAuditionActive = false,
    bool PlaybackRangeInstalled = false, MediaTime? PresentedFrameEnd = null,
    int PreparedFrameCount = 0, long PreparedBytes = 0,
    int PreparationPendingCount = 0, long PreparationPendingBytes = 0)
{
    internal VideoPreviewMedia? MediaInfo { get; init; }

    public bool IsPresentedFrameCurrent => Error is null && !IsOpening &&
        State is VideoPlaybackState.PAUSED or VideoPlaybackState.PLAYING or VideoPlaybackState.ENDED &&
        PresentedFrameTime is { } time && time <= Position &&
        (PresentedFrameEnd is not { } next || Position < next);

    public MediaTime? PresentationLateness => PresentedFrameEnd is { } next
        ? Position > next ? Position - next : MediaTime.Zero : null;
}
