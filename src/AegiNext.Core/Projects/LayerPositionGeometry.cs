namespace AegiNext.Core.Projects;

/// <summary>The position, axis, and positioning calculations that are shared by subtitle, images, and shapes do not depend on rendering or the interface framework.</summary>
public static class LayerPositionGeometry
{
    /// <summary>Normalize the anchor and offset of the parent canvas into the parent local position before the transform.</summary>
    public static ScenePoint BasePosition(LayerPosition position, ScenePoint parentSize)
    {
        return new(position.Anchor.X * parentSize.X + position.Offset.X,
            position.Anchor.Y * parentSize.Y + position.Offset.Y);
    }

    /// <summary>Normalize the content and analyze the pixel axes into local axes; the pixel axes in the old layer transformation will be superimposed by the caller.</summary>
    public static ScenePoint LocalPivot(LayerPosition position, ScenePoint origin, ScenePoint size)
    {
        return new(origin.X + position.Pivot.X * size.X, origin.Y + position.Pivot.Y * size.Y);
    }

    /// <summary>Convert the normalized axis change into a scaled, rotated parent local pixel displacement. This value is used to maintain the original position when switching axes.</summary>
    public static ScenePoint PivotDisplacement(ScenePoint previous, ScenePoint next, ScenePoint size,
        LayerTransform transform)
    {
        var x = (next.X - previous.X) * size.X * transform.ScaleX;
        var y = (next.Y - previous.Y) * size.Y * transform.ScaleY;
        var angle = transform.Rotation * Math.PI / 180;
        var cosine = Math.Cos(angle);
        var sine = Math.Sin(angle);
        return new(cosine * x - sine * y, sine * x + cosine * y);
    }

    /// <summary>Obtain the logical dimensions of the image or shape. For text, it is necessary to use actual layout measurements instead of this method.</summary>
    public static ScenePoint GraphicSize(ProjectLayer layer)
    {
        return layer.Kind switch
        {
            LayerKind.IMAGE when layer.Image is { } image => new(image.Width, image.Height),
            LayerKind.SHAPE when layer.Shape is { } shape => new(shape.Width, shape.Height),
            _ => throw new ArgumentException("The layer has no logical image or shape dimensions.", nameof(layer))
        };
    }
}
