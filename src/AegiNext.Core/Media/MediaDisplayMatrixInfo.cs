namespace AegiNext.Core.Media;

/// <summary>
/// The flow-level display shows the original text of the matrix and the reported rotation angle. The rotation angle does not replace the complete transform matrix.
/// </summary>
public sealed record MediaDisplayMatrixInfo
{
    public string? MatrixText { get; init; }

    public MediaRatio? RotationDegrees { get; init; }
}
