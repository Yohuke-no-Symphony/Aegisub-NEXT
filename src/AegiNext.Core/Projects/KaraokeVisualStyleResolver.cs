using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>It can highlight regular text, entire sentences, and individual words without changing the text layout.</summary>
public static class KaraokeVisualStyleResolver
{
    /// <summary>The default highlight filling used for the first use and without timing text preview.</summary>
    public static SceneColor DefaultHighlightColor { get; } = new(1, 0.6, 0);

    /// <summary>The unactivated appearance is parsed, and the outline mode hides the outline before it is activated.</summary>
    public static SubtitleStyle ResolveInactive(SubtitleStyle ordinary, KaraokeSegment? segment,
        KaraokeVisualStyleOverride? rangeStyle = null)
    {
        ArgumentNullException.ThrowIfNull(ordinary);
        var inactive = rangeStyle?.ApplyTo(ordinary) ?? ordinary;
        return segment?.HighlightKind == KaraokeHighlightKind.OUTLINE_STEP
            ? inactive with { StrokeWidth = 0 }
            : inactive;
    }

    /// <summary>First, inherit the highlight effect of the entire sentence or fill in the old clips. Then, merge and overwrite word by word, while retaining the font and glyph of the regular text.</summary>
    public static SubtitleStyle ResolveActive(SubtitleStyle ordinary, KaraokeHighlightStyle? highlight,
        KaraokeSegment? segment, KaraokeVisualStyleOverride? rangeStyle = null)
    {
        ArgumentNullException.ThrowIfNull(ordinary);
        var active = highlight is not null
            ? ordinary with
            {
                Fill = highlight.Fill, Stroke = highlight.Stroke, StrokeWidth = highlight.StrokeWidth,
                FillBlur = highlight.FillBlur, StrokeBlur = highlight.StrokeBlur,
                ShadowColor = highlight.ShadowColor, ShadowOffset = highlight.ShadowOffset, ShadowBlur = highlight.ShadowBlur
            }
            : ordinary with { Fill = segment?.HighlightColor ?? DefaultHighlightColor };
        return rangeStyle?.ApplyTo(active) ?? active;
    }

    /// <summary>In the ordered text range, query the state coverage of the specified grapheme. If there is no coverage, the default value will be inherited.</summary>
    public static KaraokeVisualStyleOverride? RangeStyleAt(SubtitleLine line, int utf16Offset,
        KaraokeVisualState state)
    {
        ArgumentNullException.ThrowIfNull(line);
        return StyleAt(line.KaraokeStyleSpans, utf16Offset, state);
    }

    /// <summary>In the ordered text range, query the state coverage of the specified grapheme. If there is no coverage, the default value will be inherited.</summary>
    public static KaraokeVisualStyleOverride? StyleAt(ImmutableArray<SubtitleKaraokeStyleSpan> spans,
        int utf16Offset, KaraokeVisualState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }
        var low = 0;
        var high = spans.Length - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var span = spans[middle];
            if (utf16Offset < span.Utf16Start)
            {
                high = middle - 1;
            }
            else if (utf16Offset >= span.Utf16Start + span.Utf16Length)
            {
                low = middle + 1;
            }
            else
            {
                return state == KaraokeVisualState.ACTIVE ? span.ActiveStyle : span.InactiveStyle;
            }
        }
        return null;
    }
}
