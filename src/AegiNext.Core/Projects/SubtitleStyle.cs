using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>Subtitle layout and linear color schemes that have nothing to do with the renderer. The size values use the reference units specified by Scaling.</summary>
public sealed record SubtitleStyle
{
    public SubtitleScalingSettings Scaling { get; init; } = new();
    public string FontFamily { get; init; } = "sans-serif";
    public Guid? FontAssetId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SubtitleFontVariant? FontVariant { get; init; }
    public double FontSize { get; init; } = 64;
    public double LetterSpacing { get; init; }
    public SubtitleWrapMode WrapMode { get; init; } = SubtitleWrapMode.GRAPHEME;
    public SceneColor Fill { get; init; } = SceneColor.White;
    public double FillBlur { get; init; }
    public SceneColor Stroke { get; init; } = SceneColor.Black;
    public double StrokeWidth { get; init; } = 2;
    public double StrokeBlur { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }
    public TextAlignment Alignment { get; init; } = TextAlignment.BOTTOM_CENTER;
    /// <summary>The independent text alignment of the old project is retained; the new edits are uniformly set using Alignment.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SubtitleTextAlignment? TextAlign { get; init; }
    public SubtitleMargins Margins { get; init; } = new();
    public SubtitlePosition? Position { get; init; }
    public double LineHeight { get; init; } = 1.2;
    public ScenePoint ShadowOffset { get; init; } = new(2, 2);
    public double ShadowBlur { get; init; } = 2;
    public SceneColor ShadowColor { get; init; } = new(0, 0, 0, 0.6);
}
