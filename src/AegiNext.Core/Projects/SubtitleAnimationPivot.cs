namespace AegiNext.Core.Projects;

/// <summary>The axis of the subtitle range transform originates from this point; the center changes with the current layout, and the subtitle anchor remains placed within the entire sentence.</summary>
public enum SubtitleAnimationPivot
{
    RANGE_CENTER = 0,
    SUBTITLE_ANCHOR = 1
}
