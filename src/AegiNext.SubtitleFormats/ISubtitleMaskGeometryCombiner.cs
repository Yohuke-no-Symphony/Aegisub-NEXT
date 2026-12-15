using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>Compose static vectors and rectangles in external formats into native masks, without persisting the exclusive status of the format.</summary>
public interface ISubtitleMaskGeometryCombiner
{
    /// <summary>Parse the independent positions of the two masks based on the project canvas, and retain their respective inverse semantics. If there is a failure, return the reasons for importable diagnostics.</summary>
    bool TryCombine(VectorClipMask vector, RectangleClipMask rectangle, ScenePoint canvasSize,
        out ClipMask result, out string? reason);
}
