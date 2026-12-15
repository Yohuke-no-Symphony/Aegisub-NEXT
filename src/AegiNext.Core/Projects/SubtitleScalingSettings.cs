namespace AegiNext.Core.Projects;

/// <summary>The design resolution of the subtitle size, as well as the width-to-height matching weights; zero represents width, while one represents height.</summary>
public sealed record SubtitleScalingSettings
{
    public int ReferenceWidth { get; init; } = 1920;
    public int ReferenceHeight { get; init; } = 1080;
    public double MatchWidthOrHeight { get; init; } = 0.5;
}
