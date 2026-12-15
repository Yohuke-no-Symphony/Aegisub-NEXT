namespace AegiNext.Core.Projects;

/// <summary>The subtitle follows the left, right, and shared vertical margins defined in the style reference unit.</summary>
public readonly record struct SubtitleMargins(double Left, double Right, double Vertical)
{
    /// <summary>Keep the subtitle style at the default 40-pixel margin.</summary>
    public SubtitleMargins() : this(40, 40, 40)
    {
    }
}
