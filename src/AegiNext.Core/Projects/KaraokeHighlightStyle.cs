namespace AegiNext.Core.Projects;

/// <summary>The preset used for highlighting does not change the font, size, or natural layout of the subtitle.</summary>
public sealed record KaraokeHighlightStyle
{
    public Guid PresetId { get; init; }
    public string PresetName { get; init; } = string.Empty;
    public SceneColor Fill { get; init; } = SceneColor.White;
    public SceneColor Stroke { get; init; } = SceneColor.Black;
    public double StrokeWidth { get; init; }
    public double FillBlur { get; init; }
    public double StrokeBlur { get; init; }
    public ScenePoint ShadowOffset { get; init; }
    public double ShadowBlur { get; init; }
    public SceneColor ShadowColor { get; init; } = SceneColor.Transparent;

    /// <summary>Comparing the actual rendering properties, the names and sources of the presets do not affect compatibility in appearance.</summary>
    public bool VisuallyEquals(KaraokeHighlightStyle? other)
    {
        return other is not null && Fill == other.Fill && Stroke == other.Stroke && StrokeWidth == other.StrokeWidth &&
            FillBlur == other.FillBlur && StrokeBlur == other.StrokeBlur &&
            ShadowOffset == other.ShadowOffset && ShadowBlur == other.ShadowBlur && ShadowColor == other.ShadowColor;
    }

    /// <summary>Extract the fill, outline, and shadow settings from the preset, preserving the linear HDR color.</summary>
    public static KaraokeHighlightStyle FromStyle(Guid presetId, string presetName, SubtitleStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return new()
        {
            PresetId = presetId,
            PresetName = presetName,
            Fill = style.Fill,
            Stroke = style.Stroke,
            StrokeWidth = style.StrokeWidth,
            FillBlur = style.FillBlur,
            StrokeBlur = style.StrokeBlur,
            ShadowOffset = style.ShadowOffset,
            ShadowBlur = style.ShadowBlur,
            ShadowColor = style.ShadowColor
        };
    }
}
