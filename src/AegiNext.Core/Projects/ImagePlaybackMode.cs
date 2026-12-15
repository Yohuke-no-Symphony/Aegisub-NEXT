namespace AegiNext.Core.Projects;

/// <summary>The animated clip loops until the end of the clip. It uses a specified number of loop iterations, or retains the last frame after playing once.</summary>
public enum ImagePlaybackMode
{
    LOOP,
    FILE,
    ONCE
}
