namespace AegiNext.Media.Playback;

/// <summary>
/// The transmission status of the video session; the duration of the last frame is not inferred during the termination process.
/// </summary>
public enum VideoPlaybackState
{
    CREATED,
    OPENING,
    PAUSED,
    PLAYING,
    ENDED,
    FAULTED,
    CLOSED
}
