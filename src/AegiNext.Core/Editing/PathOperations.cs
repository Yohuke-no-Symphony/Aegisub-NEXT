using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>Pure data editing of the subtitle movement path; all nodes maintain project pixel coordinates.</summary>
public static class PathOperations
{
    /// <summary>Additional path endpoints can be added. The initial control points form a straight line, and these points can be edited independently.</summary>
    public static PathGeometry AppendPoint(PathGeometry path, ScenePoint point)
    {
        Validate(path);
        Validate(point);
        if (path.Segments.Length >= 10000)
        {
            throw new InvalidOperationException("The path has reached its node limit.");
        }

        var start = path.Segments[^1].End;
        return path with { Segments = path.Segments.Add(new(Lerp(start, point, 1d / 3), Lerp(start, point, 2d / 3), point)) };
    }

    /// <summary>Using the de Casteljau algorithm to insert endpoints ensures that the original Bezier shape is accurately preserved.</summary>
    public static PathGeometry SplitSegment(PathGeometry path, int segmentIndex, double progress = 0.5)
    {
        Validate(path);
        if (segmentIndex < 0 || segmentIndex >= path.Segments.Length || !double.IsFinite(progress) || progress <= 0 || progress >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(segmentIndex), "The path segment or insertion position is invalid.");
        }

        if (path.Segments.Length >= 10000)
        {
            throw new InvalidOperationException("The path has reached its node limit.");
        }

        var start = segmentIndex == 0 ? path.Start : path.Segments[segmentIndex - 1].End;
        var segment = path.Segments[segmentIndex];
        var split = CubicBezierSubdivision.Split(start, segment, progress);
        return path with
        {
            Segments = path.Segments.SetItem(segmentIndex, split.Before).Insert(segmentIndex + 1, split.After)
        };
    }

    /// <summary>Remove the starting or ending point; internal points are connected to adjacent curves using the control handles on either side.</summary>
    public static PathGeometry RemovePoint(PathGeometry path, int pointIndex)
    {
        Validate(path);
        if (pointIndex < 0 || pointIndex > path.Segments.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(pointIndex));
        }

        if (path.Segments.Length == 1)
        {
            throw new InvalidOperationException("The motion path must have at least two endpoints.");
        }

        if (pointIndex == 0)
        {
            return path with { Start = path.Segments[0].End, Segments = path.Segments.RemoveAt(0) };
        }

        if (pointIndex == path.Segments.Length)
        {
            return path with { Segments = path.Segments.RemoveAt(pointIndex - 1) };
        }

        var before = path.Segments[pointIndex - 1];
        var after = path.Segments[pointIndex];
        return path with
        {
            Segments = path.Segments.SetItem(pointIndex - 1, new(before.Control1, after.Control2, after.End)).RemoveAt(pointIndex)
        };
    }

    private static ScenePoint Lerp(ScenePoint first, ScenePoint second, double progress) =>
        new(first.X + (second.X - first.X) * progress, first.Y + (second.Y - first.Y) * progress);

    private static void Validate(PathGeometry path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Segments.IsDefaultOrEmpty || path.Segments.Length > 10000)
        {
            throw new ArgumentException("The set of path nodes is invalid.", nameof(path));
        }

        Validate(path.Start);
        foreach (var segment in path.Segments)
        {
            Validate(segment.Control1);
            Validate(segment.Control2);
            Validate(segment.End);
        }
    }

    private static void Validate(ScenePoint point)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || Math.Abs(point.X) > 1e9 || Math.Abs(point.Y) > 1e9)
        {
            throw new ArgumentOutOfRangeException(nameof(point), "The path coordinates are invalid.");
        }
    }
}
