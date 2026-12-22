using System.Collections.Immutable;
using SkiaSharp;

namespace AegiNext.Rendering.Projects;

/// <summary>The render engine shares a immutable local layout geometry with the subtitle editor. It does not have native resources and does not require any release.</summary>
public sealed class SubtitleTextLayout
{
    private readonly SKRect emptyCaret;

    internal SubtitleTextLayout(string text, SKRect bounds, SKPoint basePosition, SKPoint pivot, SKRect inkBounds,
        ImmutableArray<SubtitleTextRunGeometry> runs, ImmutableArray<SubtitleGraphemeGeometry> graphemes, SKRect emptyCaret)
    {
        Text = text;
        Bounds = bounds;
        BasePosition = basePosition;
        Pivot = pivot;
        InkBounds = inkBounds;
        Runs = runs;
        Graphemes = graphemes;
        this.emptyCaret = emptyCaret;
    }

    public string Text { get; }
    /// <summary>The placement box includes shaped spaces at the edges of each explicit line.</summary>
    public SKRect Bounds { get; }
    /// <summary>Local glyph and decoration bounds before range transforms, excluding blank advances.</summary>
    public SKRect InkBounds { get; }
    public SKPoint BasePosition { get; }
    public SKPoint Pivot { get; }
    public bool HasInk => !InkBounds.IsEmpty;
    public ImmutableArray<SubtitleTextRunGeometry> Runs { get; }
    public ImmutableArray<SubtitleGraphemeGeometry> Graphemes { get; }

    /// <summary>Return the grapheme closest to the pointer, and insert it on the side. All results are located within the boundaries of complete graphemes.</summary>
    public SubtitleTextHit HitTest(SKPoint point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(point));
        }
        if (Graphemes.IsEmpty)
        {
            return new(0, 0, 0, false);
        }
        var nearest = Graphemes[0];
        var distance = float.PositiveInfinity;
        foreach (var grapheme in Graphemes)
        {
            if (ProjectionHidden(grapheme))
            {
                continue;
            }
            var dx = Math.Max(Math.Max(grapheme.Bounds.Left - point.X, 0), point.X - grapheme.Bounds.Right);
            var dy = Math.Max(Math.Max(grapheme.Bounds.Top - point.Y, 0), point.Y - grapheme.Bounds.Bottom);
            var next = Math.Min(dx * dx + dy * dy,
                Math.Min(CaretDistance(point, grapheme.LeadingCaret), CaretDistance(point, grapheme.TrailingCaret)));
            if (grapheme.UntransformedBounds is { } original && grapheme.TryUnmapVisiblePoint(point, out var local) &&
                original.Contains(local))
            {
                next = 0;
            }
            if (next < distance)
            {
                nearest = grapheme;
                distance = next;
            }
        }
        if (!float.IsFinite(distance))
        {
            return new(0, 0, 0, false);
        }
        var trailing = CaretDistance(point, nearest.TrailingCaret) < CaretDistance(point, nearest.LeadingCaret);
        return new(trailing ? nearest.Utf16Start + nearest.Utf16Length : nearest.Utf16Start,
            nearest.Utf16Start, nearest.Utf16Length, trailing);
    }

    private static float CaretDistance(SKPoint point, SKRect caret)
    {
        var dx = point.X - caret.Left;
        var dy = Math.Max(Math.Max(caret.Top - point.Y, 0), point.Y - caret.Bottom);
        return dx * dx + dy * dy;
    }

    private static bool ProjectionHidden(SubtitleGraphemeGeometry grapheme) => grapheme.ProjectionMapping is { } projection &&
        (grapheme.Bounds.IsEmpty || !projection.Matrix.TryInvert(out _));

    /// <summary>Obtain the cursor at the full grapheme boundary; for soft line breaks, prioritize using the starting point of the next layout row.</summary>
    public SKRect GetCaretBounds(int utf16Offset)
    {
        if (utf16Offset < 0 || utf16Offset > Text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(utf16Offset));
        }
        foreach (var grapheme in Graphemes)
        {
            if (grapheme.Utf16Start == utf16Offset)
            {
                return grapheme.LeadingCaret;
            }
        }
        if (utf16Offset == Text.Length)
        {
            return Graphemes.IsEmpty ? emptyCaret : Graphemes[^1].TrailingCaret;
        }
        throw new ArgumentOutOfRangeException(nameof(utf16Offset), "The caret cannot split a grapheme.");
    }

    /// <summary>Obtain the row-by-row rectangles of the grapheme safe zone, without merging different layout rows.</summary>
    public ImmutableArray<SKRect> GetSelectionRects(int utf16Start, int utf16Length)
    {
        if (utf16Length < 0 || (long)utf16Start + utf16Length > Text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(utf16Length));
        }
        GetCaretBounds(utf16Start);
        GetCaretBounds(utf16Start + utf16Length);
        if (utf16Length == 0)
        {
            return [];
        }
        var result = ImmutableArray.CreateBuilder<SKRect>();
        var line = -1;
        foreach (var grapheme in Graphemes)
        {
            if (grapheme.Utf16Start < utf16Start || grapheme.Utf16Start >= utf16Start + utf16Length)
            {
                continue;
            }
            if (ProjectionHidden(grapheme))
            {
                continue;
            }
            var bounds = grapheme.Bounds;
            if (bounds.Width <= 0)
            {
                bounds.Right = bounds.Left + Math.Max(1, bounds.Height / 8);
            }
            if (line == grapheme.LineIndex)
            {
                result[^1] = SKRect.Union(result[^1], bounds);
            }
            else
            {
                result.Add(bounds);
                line = grapheme.LineIndex;
            }
        }
        return result.ToImmutable();
    }
}
