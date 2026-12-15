using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>Transitory word-by-word visual editing; the two components of shadow inherit the valid values of each word independently, without changing the project's storage structure.</summary>
public sealed record KaraokeVisualStyleEdit
{
    public SceneColor? Fill { get; init; }
    public SceneColor? Stroke { get; init; }
    public double? StrokeWidth { get; init; }
    public double? FillBlur { get; init; }
    public double? StrokeBlur { get; init; }
    public double? ShadowX { get; init; }
    public double? ShadowY { get; init; }
    public double? ShadowBlur { get; init; }
    public SceneColor? ShadowColor { get; init; }
    public bool HasChanges => Fill.HasValue || Stroke.HasValue || StrokeWidth.HasValue || ShadowX.HasValue ||
        ShadowY.HasValue || ShadowBlur.HasValue || ShadowColor.HasValue || FillBlur.HasValue || StrokeBlur.HasValue;

    /// <summary>Based on the effective shadows of the current characters, the significantly modified components will be converted into persistent visual effects.</summary>
    public KaraokeVisualStyleOverride ToOverride(SubtitleStyle current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return new()
        {
            Fill = Fill, Stroke = Stroke, StrokeWidth = StrokeWidth, ShadowColor = ShadowColor, ShadowBlur = ShadowBlur,
            FillBlur = FillBlur, StrokeBlur = StrokeBlur,
            ShadowOffset = ShadowX.HasValue || ShadowY.HasValue
                ? new(ShadowX ?? current.ShadowOffset.X, ShadowY ?? current.ShadowOffset.Y) : null
        };
    }

    /// <summary>Merge the fields that have been explicitly modified, while retaining the unchanged shadow components.</summary>
    public KaraokeVisualStyleEdit Merge(KaraokeVisualStyleEdit overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        return this with
        {
            Fill = overlay.Fill ?? Fill, Stroke = overlay.Stroke ?? Stroke, StrokeWidth = overlay.StrokeWidth ?? StrokeWidth,
            FillBlur = overlay.FillBlur ?? FillBlur, StrokeBlur = overlay.StrokeBlur ?? StrokeBlur,
            ShadowX = overlay.ShadowX ?? ShadowX, ShadowY = overlay.ShadowY ?? ShadowY,
            ShadowBlur = overlay.ShadowBlur ?? ShadowBlur, ShadowColor = overlay.ShadowColor ?? ShadowColor
        };
    }

    /// <summary>Convert all visual fields of the preset style into a single, precise edit, ignoring the text layout fields.</summary>
    public static KaraokeVisualStyleEdit FromStyle(SubtitleStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new()
        {
            Fill = style.Fill, Stroke = style.Stroke, StrokeWidth = style.StrokeWidth, ShadowColor = style.ShadowColor,
            FillBlur = style.FillBlur, StrokeBlur = style.StrokeBlur,
            ShadowX = style.ShadowOffset.X, ShadowY = style.ShadowOffset.Y, ShadowBlur = style.ShadowBlur
        };
    }
}
