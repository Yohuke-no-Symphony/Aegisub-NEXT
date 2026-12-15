namespace AegiNext.Core.Projects;

/// <summary>The directivity linearity with project reference as the scale is defined as sRGB; RGB can exceed 1, and Alpha ranges from [0,1].</summary>
public readonly record struct SceneColor(double Red, double Green, double Blue, double Alpha = 1)
{
    public static SceneColor White => new(1, 1, 1);
    public static SceneColor Black => new(0, 0, 0);
    public static SceneColor Transparent => new(0, 0, 0, 0);
}
