using AegiNext.Core.Timing;

namespace AegiNext.Media.Decoding;

/// <summary>Display the time and traceable basis; the derived time will not be recorded in the original PTS or best-effort fields.</summary>
public sealed record VideoFrameDisplayTiming(MediaTimestamp Timestamp, VideoDisplayTimingEvidence Evidence)
{
    /// <summary>It indicates whether the displayed time includes frame duration, declared frame rate, or information related to the starting point of the stream.</summary>
    public bool IsDerived => (Evidence & (VideoDisplayTimingEvidence.PreviousFrameDuration |
        VideoDisplayTimingEvidence.DeclaredFrameRate | VideoDisplayTimingEvidence.StreamStart)) != 0;
}
