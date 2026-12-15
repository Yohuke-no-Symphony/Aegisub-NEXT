using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;
using SkiaSharp;

namespace AegiNext.Rendering.SubtitleFormats;

/// <summary>Reuse the subtitle render's mask geometry, and compose the static cuts in ASS into native closed paths.</summary>
public sealed class AssMaskGeometryCombiner : ISubtitleMaskGeometryCombiner
{
    /// <summary>Analyze the positioning based on the project canvas, and then perform intersection, difference, or union operations using the opposite states of the two cuts. Empty areas are retained as zero-area rectangles.</summary>
    public bool TryCombine(VectorClipMask vector, RectangleClipMask rectangle, ScenePoint canvasSize,
        out ClipMask result, out string? reason)
    {
        ArgumentNullException.ThrowIfNull(vector);
        ArgumentNullException.ThrowIfNull(rectangle);
        result = vector;
        reason = null;
        using var vectorPath = ClipMaskGeometry.Create(vector, canvasSize);
        using var rectanglePath = ClipMaskGeometry.Create(rectangle, canvasSize);
        var operation = (vector.Inverted, rectangle.Inverted) switch
        {
            (false, false) => SKPathOp.Intersect,
            (false, true) => SKPathOp.Difference,
            (true, false) => SKPathOp.ReverseDifference,
            _ => SKPathOp.Union
        };
        using var combined = vectorPath.Op(rectanglePath, operation);
        if (combined is null)
        {
            reason = "The path engine could not combine the static clipping geometry.";
            return false;
        }
        using var winding = combined.ToWinding();
        if (winding is null)
        {
            reason = "The path engine could not preserve nonzero winding for the combined clipping geometry.";
            return false;
        }
        if (!SkiaMaskContours.TryCreate(winding, out var contours, out reason))
        {
            return false;
        }
        var inverted = vector.Inverted && rectangle.Inverted;
        result = contours.IsEmpty
            ? new RectangleClipMask { Inverted = inverted }
            : new VectorClipMask { Contours = contours, Inverted = inverted };
        result = ClipMaskPlacementGeometry.CreatePlacement(result, canvasSize);
        return true;
    }
}
