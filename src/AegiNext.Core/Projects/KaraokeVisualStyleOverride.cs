using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The visual coverage before or after the karaoke performance does not change the font, font size, or layout geometry.</summary>
public sealed record KaraokeVisualStyleOverride
{
    public SceneColor? Fill { get; init; }
    public SceneColor? Stroke { get; init; }
    public double? StrokeWidth { get; init; }
    public double? FillBlur { get; init; }
    public double? StrokeBlur { get; init; }
    public ScenePoint? ShadowOffset { get; init; }
    public double? ShadowBlur { get; init; }
    public SceneColor? ShadowColor { get; init; }

    [JsonIgnore]
    public bool HasOverrides => Fill.HasValue || Stroke.HasValue || StrokeWidth.HasValue || ShadowOffset.HasValue ||
        ShadowBlur.HasValue || ShadowColor.HasValue || FillBlur.HasValue || StrokeBlur.HasValue;

    /// <summary>Only those fields that are explicitly specified for merging will be kept. Explicit zeros and transparent colors will also be retained as part of the merge process.</summary>
    public KaraokeVisualStyleOverride Merge(KaraokeVisualStyleOverride overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        return this with
        {
            Fill = overlay.Fill ?? Fill, Stroke = overlay.Stroke ?? Stroke, StrokeWidth = overlay.StrokeWidth ?? StrokeWidth,
            FillBlur = overlay.FillBlur ?? FillBlur, StrokeBlur = overlay.StrokeBlur ?? StrokeBlur,
            ShadowOffset = overlay.ShadowOffset ?? ShadowOffset, ShadowBlur = overlay.ShadowBlur ?? ShadowBlur,
            ShadowColor = overlay.ShadowColor ?? ShadowColor
        };
    }

    /// <summary>Overwrite the rendering properties, preserving all text formatting settings.</summary>
    public SubtitleStyle ApplyTo(SubtitleStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return style with
        {
            Fill = Fill ?? style.Fill,
            Stroke = Stroke ?? style.Stroke,
            StrokeWidth = StrokeWidth ?? style.StrokeWidth,
            FillBlur = FillBlur ?? style.FillBlur,
            StrokeBlur = StrokeBlur ?? style.StrokeBlur,
            ShadowOffset = ShadowOffset ?? style.ShadowOffset,
            ShadowBlur = ShadowBlur ?? style.ShadowBlur,
            ShadowColor = ShadowColor ?? style.ShadowColor
        };
    }
}
