using AegiNext.Core.Projects;
using SkiaSharp;

namespace AegiNext.Rendering.Projects;

/// <summary>The project shares the contour as a Skia path, which is used for drawing, intersection detection, and displaying the canvas contour.</summary>
public static class ProjectShapeGeometry
{
    /// <summary>Create local coordinate paths; the caller is responsible for releasing them.</summary>
    public static SKPath CreatePath(LayerShape shape)
    {
        var geometry = ShapeGeometry.CreatePath(shape);
        var path = new SKPath();
        path.MoveTo((float)geometry.Start.X, (float)geometry.Start.Y);
        foreach (var segment in geometry.Segments)
        {
            path.CubicTo((float)segment.Control1.X, (float)segment.Control1.Y, (float)segment.Control2.X,
                (float)segment.Control2.Y, (float)segment.End.X, (float)segment.End.Y);
        }
        if (geometry.Closed)
        {
            path.Close();
        }
        return path;
    }
}
