namespace AegiNext.Desktop.Controls;

/// <summary>The components involved in a keyframe operation are consistent with the order of animation values.</summary>
[Flags]
public enum TimelineComponentMask
{
    NONE = 0,
    FIRST = 1,
    SECOND = 2,
    THIRD = 4,
    FOURTH = 8
}
