namespace AegiNext.Core.Projects;

/// <summary>Using a double-precision plane homogeneous projection of column vectors; retaining the denominator sign for forward trimming.</summary>
public readonly record struct ProjectionMatrix3x3(double M11, double M12, double M13,
    double M21, double M22, double M23, double M31, double M32, double M33)
{
    public static ProjectionMatrix3x3 Identity { get; } = new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    /// <summary>Returns the homogeneous denominator of the projection point.</summary>
    public double W(ScenePoint point) => M31 * point.X + M32 * point.Y + M33;

    /// <summary>The mapping has determined the points that belong to the valid projection domain.</summary>
    public ScenePoint Map(ScenePoint point)
    {
        var w = W(point);
        return new((M11 * point.X + M12 * point.Y + M13) / w,
            (M21 * point.X + M22 * point.Y + M23) / w);
    }

    /// <summary>Points that are mapped to finite values and satisfy the forward denominator condition.</summary>
    public bool TryMap(ScenePoint point, out ScenePoint result, double minimumW = 0)
    {
        var w = W(point);
        if (!double.IsFinite(w) || w == 0 || w < minimumW)
        {
            result = default;
            return false;
        }
        result = Map(point);
        return double.IsFinite(result.X) && double.IsFinite(result.Y);
    }

    /// <summary>After the inverse mapping, it is necessary to reconfirm the forward visible range of the original projection.</summary>
    public bool TryUnmap(ScenePoint point, out ScenePoint result, double minimumW = SceneProjection.NEAR_PLANE_RATIO)
    {
        if (TryInvert(out var inverse) && inverse.TryMap(point, out result, double.NegativeInfinity) &&
            TryMap(result, out _, minimumW))
        {
            return true;
        }
        result = default;
        return false;
    }

    /// <summary>Find the inverse of the non-singular projection matrix.</summary>
    public bool TryInvert(out ProjectionMatrix3x3 inverse)
    {
        var a = M22 * M33 - M23 * M32;
        var b = M23 * M31 - M21 * M33;
        var c = M21 * M32 - M22 * M31;
        var determinant = M11 * a + M12 * b + M13 * c;
        var errorScale = Math.Abs(M11) * (Math.Abs(M22 * M33) + Math.Abs(M23 * M32)) +
                         Math.Abs(M12) * (Math.Abs(M23 * M31) + Math.Abs(M21 * M33)) +
                         Math.Abs(M13) * (Math.Abs(M21 * M32) + Math.Abs(M22 * M31));
        if (!double.IsFinite(determinant) || Math.Abs(determinant) <= 16 * 2.2204460492503131e-16 * errorScale)
        {
            inverse = default;
            return false;
        }
        inverse = new(a / determinant, (M13 * M32 - M12 * M33) / determinant,
            (M12 * M23 - M13 * M22) / determinant,
            b / determinant, (M11 * M33 - M13 * M31) / determinant,
            (M13 * M21 - M11 * M23) / determinant,
            c / determinant, (M12 * M31 - M11 * M32) / determinant,
            (M11 * M22 - M12 * M21) / determinant);
        return inverse.IsFinite;
    }

    public bool IsFinite => double.IsFinite(M11) && double.IsFinite(M12) && double.IsFinite(M13) &&
        double.IsFinite(M21) && double.IsFinite(M22) && double.IsFinite(M23) &&
        double.IsFinite(M31) && double.IsFinite(M32) && double.IsFinite(M33);

    /// <summary>The polygon is cut along the forward half-plane in the source plane.</summary>
    public IReadOnlyList<ScenePoint> Clip(IReadOnlyList<ScenePoint> polygon,
        double minimumW = SceneProjection.NEAR_PLANE_RATIO)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        var result = new List<ScenePoint>();
        if (polygon.Count == 0)
        {
            return result;
        }
        var previous = polygon[^1];
        var previousW = W(previous);
        foreach (var current in polygon)
        {
            var currentW = W(current);
            var previousInside = double.IsFinite(previousW) && previousW >= minimumW;
            var currentInside = double.IsFinite(currentW) && currentW >= minimumW;
            if (previousInside != currentInside && double.IsFinite(previousW) && double.IsFinite(currentW))
            {
                var fraction = (minimumW - previousW) / (currentW - previousW);
                result.Add(new(previous.X + fraction * (current.X - previous.X),
                    previous.Y + fraction * (current.Y - previous.Y)));
            }
            if (currentInside)
            {
                result.Add(current);
            }
            previous = current;
            previousW = currentW;
        }
        return result;
    }

    /// <summary>In the compose projection, the matrix on the right side acts on the source point first.</summary>
    public static ProjectionMatrix3x3 operator *(ProjectionMatrix3x3 left, ProjectionMatrix3x3 right) => new(
        left.M11 * right.M11 + left.M12 * right.M21 + left.M13 * right.M31,
        left.M11 * right.M12 + left.M12 * right.M22 + left.M13 * right.M32,
        left.M11 * right.M13 + left.M12 * right.M23 + left.M13 * right.M33,
        left.M21 * right.M11 + left.M22 * right.M21 + left.M23 * right.M31,
        left.M21 * right.M12 + left.M22 * right.M22 + left.M23 * right.M32,
        left.M21 * right.M13 + left.M22 * right.M23 + left.M23 * right.M33,
        left.M31 * right.M11 + left.M32 * right.M21 + left.M33 * right.M31,
        left.M31 * right.M12 + left.M32 * right.M22 + left.M33 * right.M32,
        left.M31 * right.M13 + left.M32 * right.M23 + left.M33 * right.M33);
}
