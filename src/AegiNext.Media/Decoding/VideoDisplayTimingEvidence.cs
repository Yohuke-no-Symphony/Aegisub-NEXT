namespace AegiNext.Media.Decoding;

/// <summary>The anchor used for displaying the time and the basis for its derivation; does not change the original timestamp of the frame.</summary>
[Flags]
public enum VideoDisplayTimingEvidence
{
    OriginalPts = 1,
    BestEffortTimestamp = 2,
    PreviousFrameDuration = 4,
    DeclaredFrameRate = 8,
    StreamStart = 16
}
