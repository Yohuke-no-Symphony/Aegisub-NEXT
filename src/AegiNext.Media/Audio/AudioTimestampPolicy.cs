namespace AegiNext.Media.Audio;

/// <summary>Choose to retain the original media timing intervals, or use the sampling time semantics defined in FFmpeg's async=1 option on the training side.</summary>
public enum AudioTimestampPolicy
{
    PRESERVE_DISCONTINUITIES = 0,
    FFMPEG_ASYNC_ONE = 1
}
