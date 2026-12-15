namespace AegiNext.Core.Projects;

/// <summary>A complete three-dimensional vector; native displacement is measured in project pixels, rotation is measured in angles, and the positive Z-axis in space points towards the depths of the screen.</summary>
public readonly record struct SceneVector3(double X, double Y, double Z)
{
    /// <summary>Add the two sets of three-dimensional displacements together.</summary>
    public static SceneVector3 operator +(SceneVector3 left, SceneVector3 right) =>
        new(left.X + right.X, left.Y + right.Y, left.Z + right.Z);
}
