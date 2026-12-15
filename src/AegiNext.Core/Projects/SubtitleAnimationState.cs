namespace AegiNext.Core.Projects;

/// <summary>Independent subtitle rendering state; layout and local transforms only apply to the normal state.</summary>
public enum SubtitleAnimationState
{
    NORMAL = 0,
    ACTIVE = 1,
    INACTIVE = 2
}
