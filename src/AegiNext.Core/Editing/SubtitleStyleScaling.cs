using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>The subtitle refers to the direct conversion between units and project pixels; no changes are made to the original snapshot, motion coordinates, or colors.</summary>
public static class SubtitleStyleScaling
{
    /// <summary>In the logarithmic space, the mix of width-to-height ratios returns a common scaling factor for all subtitle sizes.</summary>
    public static double GetScaleFactor(SubtitleScalingSettings settings, int canvasWidth, int canvasHeight)
    {
        ProjectValidator.ValidateSubtitleScaling(settings);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(canvasWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(canvasHeight);
        var widthRatio = (double)canvasWidth / settings.ReferenceWidth;
        var heightRatio = (double)canvasHeight / settings.ReferenceHeight;
        if (widthRatio == heightRatio)
        {
            return widthRatio;
        }
        return settings.MatchWidthOrHeight switch
        {
            0 => widthRatio,
            1 => heightRatio,
            _ => Math.Exp(Math.Log(widthRatio) * (1 - settings.MatchWidthOrHeight) +
                Math.Log(heightRatio) * settings.MatchWidthOrHeight)
        };
    }

    /// <summary>Projections are performed onto the target canvas' pixels. The resulting dimensions remain equal to those of the canvas. Repeated projections do not accumulate over time, meaning that scaling effects are not cumulative.</summary>
    public static SubtitleStyle ToCanvasUnits(SubtitleStyle style, int canvasWidth, int canvasHeight)
    {
        return ConvertUnits(style, CanvasSettings(canvasWidth, canvasHeight), canvasWidth, canvasHeight);
    }

    /// <summary>The subtitle and its inline, highlighted appearance are represented as canvas pixels. The time, text identity, and range movement coordinates are retained.</summary>
    public static SubtitleLine ToCanvasUnits(SubtitleLine line, int canvasWidth, int canvasHeight)
    {
        return ConvertUnits(line, CanvasSettings(canvasWidth, canvasHeight), canvasWidth, canvasHeight);
    }

    /// <summary>Convert the style to a different reference system, while maintaining its actual appearance within the specified canvas.</summary>
    public static SubtitleStyle ConvertUnits(SubtitleStyle style, SubtitleScalingSettings target,
        int canvasWidth, int canvasHeight)
    {
        ArgumentNullException.ThrowIfNull(style);
        var sourceScale = GetScaleFactor(style.Scaling, canvasWidth, canvasHeight);
        var targetScale = GetScaleFactor(target, canvasWidth, canvasHeight);
        return style.Scaling == target ? style : ScaleDimensions(style, sourceScale / targetScale) with { Scaling = target };
    }

    /// <summary>Convert an entire row and all its individual elements to the target reference unit; the layer tracks are converted independently by their owners.</summary>
    public static SubtitleLine ConvertUnits(SubtitleLine line, SubtitleScalingSettings target,
        int canvasWidth, int canvasHeight)
    {
        ArgumentNullException.ThrowIfNull(line);
        var sourceScale = GetScaleFactor(line.Style.Scaling, canvasWidth, canvasHeight);
        var targetScale = GetScaleFactor(target, canvasWidth, canvasHeight);
        if (line.Style.Scaling == target)
        {
            return line;
        }
        var scaled = ScaleDimensions(line, sourceScale / targetScale);
        return scaled with { Style = scaled.Style with { Scaling = target } };
    }

    /// <summary>Scale the entire row to adjust its dimensions. Please refer to the settings, and keep the text position unchanged.</summary>
    public static SubtitleLine ScaleDimensions(SubtitleLine line, double factor)
    {
        ArgumentNullException.ThrowIfNull(line);
        CheckFactor(factor);
        if (factor == 1)
        {
            return line;
        }
        return line with
        {
            Style = ScaleDimensions(line.Style, factor),
            InlineSpans = line.InlineSpans.Select(span => span with
            {
                Style = ScaleDimensions(span.Style, factor)
            }).ToImmutableArray(),
            KaraokeStyle = line.KaraokeStyle is { } highlight ? ScaleDimensions(highlight, factor) : null,
            KaraokeStyleSpans = line.KaraokeStyleSpans.Select(span => span with
            {
                ActiveStyle = span.ActiveStyle is { } active ? ScaleDimensions(active, factor) : null,
                InactiveStyle = span.InactiveStyle is { } inactive ? ScaleDimensions(inactive, factor) : null
            }).ToImmutableArray()
        };
    }

    /// <summary>Only the size properties are scaled, while the reference settings, anchors, pivot points, row height scaling, and colors remain unchanged.</summary>
    public static SubtitleStyle ScaleDimensions(SubtitleStyle style, double factor)
    {
        ArgumentNullException.ThrowIfNull(style);
        CheckFactor(factor);
        if (factor == 1)
        {
            return style;
        }
        return style with
        {
            FontSize = style.FontSize * factor,
            LetterSpacing = style.LetterSpacing * factor,
            FillBlur = style.FillBlur * factor,
            StrokeWidth = style.StrokeWidth * factor,
            StrokeBlur = style.StrokeBlur * factor,
            Margins = new(style.Margins.Left * factor, style.Margins.Right * factor, style.Margins.Vertical * factor),
            ShadowOffset = ScalePoint(style.ShadowOffset, factor),
            ShadowBlur = style.ShadowBlur * factor,
            Position = style.Position is { } position ? position with { Offset = ScalePoint(position.Offset, factor) } : null
        };
    }

    /// <summary>Scale the local dimensions accordingly, while retaining the inherited null values, explicit zeros, as well as font and color settings.</summary>
    public static SubtitleInlineStyleOverride ScaleDimensions(SubtitleInlineStyleOverride style, double factor)
    {
        ArgumentNullException.ThrowIfNull(style);
        CheckFactor(factor);
        return factor == 1 ? style : style with
        {
            FontSize = style.FontSize * factor,
            LetterSpacing = style.LetterSpacing * factor,
            FillBlur = style.FillBlur * factor,
            StrokeWidth = style.StrokeWidth * factor,
            StrokeBlur = style.StrokeBlur * factor,
            ShadowOffset = style.ShadowOffset is { } offset ? ScalePoint(offset, factor) : null,
            ShadowBlur = style.ShadowBlur * factor
        };
    }

    /// <summary>Scale the highlight size of the entire sentence, while retaining the preset identity and color.</summary>
    public static KaraokeHighlightStyle ScaleDimensions(KaraokeHighlightStyle style, double factor)
    {
        ArgumentNullException.ThrowIfNull(style);
        CheckFactor(factor);
        return factor == 1 ? style : style with
        {
            FillBlur = style.FillBlur * factor,
            StrokeWidth = style.StrokeWidth * factor,
            StrokeBlur = style.StrokeBlur * factor,
            ShadowOffset = ScalePoint(style.ShadowOffset, factor),
            ShadowBlur = style.ShadowBlur * factor
        };
    }

    /// <summary>The size of the highlight state is scaled to cover, while retaining the inherited null and explicit zero values.</summary>
    public static KaraokeVisualStyleOverride ScaleDimensions(KaraokeVisualStyleOverride style, double factor)
    {
        ArgumentNullException.ThrowIfNull(style);
        CheckFactor(factor);
        return factor == 1 ? style : style with
        {
            FillBlur = style.FillBlur * factor,
            StrokeWidth = style.StrokeWidth * factor,
            StrokeBlur = style.StrokeBlur * factor,
            ShadowOffset = style.ShadowOffset is { } offset ? ScalePoint(offset, factor) : null,
            ShadowBlur = style.ShadowBlur * factor
        };
    }

    /// <summary>Restore the measured positions in the canvas to the saved reference units; keep the anchor points and the axis at normalized values.</summary>
    public static SubtitlePosition ToReferencePosition(SubtitlePosition position, SubtitleScalingSettings settings,
        int canvasWidth, int canvasHeight)
    {
        ArgumentNullException.ThrowIfNull(position);
        var scale = GetScaleFactor(settings, canvasWidth, canvasHeight);
        return scale == 1 ? position : position with { Offset = ScalePoint(position.Offset, 1 / scale) };
    }

    /// <summary>Determine whether the animation properties belong to the subtitle reference size; layer movement, masks, and general blur still use project units.</summary>
    public static bool IsStyleDimension(AnimationProperty property) => property is
        AnimationProperty.FONT_SIZE or AnimationProperty.LETTER_SPACING or AnimationProperty.STROKE_WIDTH or
        AnimationProperty.FILL_BLUR or AnimationProperty.STROKE_BLUR or AnimationProperty.SHADOW_OFFSET or
        AnimationProperty.SHADOW_BLUR;

    /// <summary>Scale the animated values of the subtitles that have been calculated, while retaining the color and layer coordinates.</summary>
    public static AnimationValue ScaleDimensions(AnimationProperty property, AnimationValue value, double factor)
    {
        CheckFactor(factor);
        if (factor == 1 || !IsStyleDimension(property))
        {
            return value;
        }
        return property == AnimationProperty.SHADOW_OFFSET
            ? ScalePoint(value.Vector, factor) : value.Scalar * factor;
    }

    /// <summary>Scale the subtitle size based on keyframes and target values; the multiplication operation itself is a dimensionless coefficient.</summary>
    public static AnimationTrack ScaleDimensions(AnimationTrack track, double factor)
    {
        ArgumentNullException.ThrowIfNull(track);
        CheckFactor(factor);
        if (factor == 1 || !IsStyleDimension(track.Property))
        {
            return track;
        }
        return track with
        {
            InitialValue = track.InitialValue is { } initial ? ScaleDimensions(track.Property, initial, factor) : null,
            Keyframes = track.Keyframes.Select(frame => frame with
            {
                Value = ScaleDimensions(track.Property, frame.Value, factor)
            }).ToImmutableArray(),
            Transforms = track.Transforms.Select(operation => operation.Mode == AnimationTransformMode.MULTIPLY_BY
                ? operation : operation with { Value = ScaleDimensions(track.Property, operation.Value, factor) }).ToImmutableArray()
        };
    }

    /// <summary>The subtitle owner's visual animation tracks are preserved, along with all non-size-related tracks.</summary>
    public static ImmutableArray<AnimationTrack> ScaleDimensions(ImmutableArray<AnimationTrack> tracks, double factor)
    {
        CheckFactor(factor);
        return factor == 1 || tracks.IsDefaultOrEmpty || !tracks.Any(track => IsStyleDimension(track.Property))
            ? tracks : tracks.Select(track => ScaleDimensions(track, factor)).ToImmutableArray();
    }

    private static SubtitleScalingSettings CanvasSettings(int width, int height) => new()
    {
        ReferenceWidth = width, ReferenceHeight = height
    };

    private static ScenePoint ScalePoint(ScenePoint point, double factor) => new(point.X * factor, point.Y * factor);

    private static void CheckFactor(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "The subtitle size conversion coefficient must be a finite positive number.");
        }
    }
}
