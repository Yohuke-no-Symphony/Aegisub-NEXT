using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>The script targets and text are grouped to parse into the continuous grapheme range in the original text, without relying on layout or render resources.</summary>
public static class EffectScriptGroupResolver
{
    private const int MAXIMUM_GROUPS = 256;

    /// <summary>Group within the current range or explicit subtitle targets, preserving the original text and separator; the return order is determined by the scope. Invalid boundaries or budget-related source positions are diagnosed.</summary>
    public static ImmutableArray<EffectScriptTextGroup> Resolve(EffectScriptScope scope, SubtitleLine subtitle,
        AnimationTrackTarget? context = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(subtitle);
        ArgumentNullException.ThrowIfNull(subtitle.Text);
        ArgumentNullException.ThrowIfNull(scope.Target);
        ArgumentNullException.ThrowIfNull(scope.Unit);
        if (!Enum.IsDefined(scope.Order) || !Enum.IsDefined(scope.Unit.Kind))
        {
            throw Error(scope, "The target, unit, or order of text grouping is invalid.");
        }
        if (scope.Unit.Kind == EffectScriptUnitKind.CHUNK && scope.Unit.Count <= 0)
        {
            throw Error(scope, "The grapheme count for chunk must be greater than zero.");
        }
        if (scope.Unit.Kind == EffectScriptUnitKind.SPLIT && (scope.Unit.Delimiters.IsDefaultOrEmpty ||
            scope.Unit.Delimiters.Any(delimiter => string.IsNullOrEmpty(delimiter))))
        {
            throw Error(scope, "The \"split\" operation requires at least one non-empty character delimiter.");
        }

        var text = subtitle.Text;
        var boundaries = new SubtitleTextBoundaries(text);
        var (start, end) = ResolveSource(scope, subtitle, context, boundaries);
        var groups = ImmutableArray.CreateBuilder<EffectScriptTextGroup>();
        switch (scope.Unit.Kind)
        {
            case EffectScriptUnitKind.GROUP:
                Add(scope, text, start, end, groups);
                break;
            case EffectScriptUnitKind.GRAPHEME:
                AddGraphemes(scope, text, boundaries, start, end, groups);
                break;
            case EffectScriptUnitKind.CHUNK:
                AddChunks(scope, text, boundaries, start, end, groups);
                break;
            case EffectScriptUnitKind.WORD:
                AddWords(scope, text, boundaries, start, end, groups);
                break;
            case EffectScriptUnitKind.LINE:
                foreach (var line in Lines(text, boundaries, start, end))
                {
                    Add(scope, text, line.Start, line.End, groups);
                }
                break;
            case EffectScriptUnitKind.PARAGRAPH:
                AddParagraphs(scope, text, boundaries, start, end, groups);
                break;
            case EffectScriptUnitKind.SPLIT:
                AddSplit(scope, text, boundaries, start, end, groups);
                break;
            case EffectScriptUnitKind.KARAOKE:
                AddKaraoke(scope, subtitle, boundaries, start, end, groups);
                break;
            default:
                throw Error(scope, "Unknown text grouping unit.");
        }

        var result = groups.ToImmutable();
        return scope.Order == EffectScriptOrder.REVERSE ? result.Reverse().ToImmutableArray() : result;
    }

    private static (int Start, int End) ResolveSource(EffectScriptScope scope, SubtitleLine subtitle,
        AnimationTrackTarget? context, SubtitleTextBoundaries boundaries)
    {
        switch (scope.Target.Kind)
        {
            case EffectScriptTargetKind.SUBTITLE:
                return (0, subtitle.Text.Length);
            case EffectScriptTargetKind.CURRENT:
                if (context?.TextRangeId is not { } id)
                {
                    return (0, subtitle.Text.Length);
                }
                var range = subtitle.AnimationRanges.FirstOrDefault(range => range.Id == id);
                if (range is null)
                {
                    throw EffectScriptException.ForSubtitleTarget(
                        "The current text animation range does not belong to the target subtitle.", scope.Line, scope.Column);
                }
                var rangeEnd = (long)range.Utf16Start + range.Utf16Length;
                if (range.Utf16Start < 0 || range.Utf16Length <= 0 || rangeEnd > subtitle.Text.Length)
                {
                    throw EffectScriptException.ForSubtitleTarget(
                        "The current text animation range is empty or extends past the target subtitle.", scope.Line, scope.Column);
                }
                if (!boundaries.Contains(range.Utf16Start) || !boundaries.Contains((int)rangeEnd))
                {
                    throw Error(scope, "The current text animation range cannot split a grapheme.");
                }
                return (range.Utf16Start, (int)rangeEnd);
            case EffectScriptTargetKind.RANGE:
                var first = (long)scope.Target.Start - 1;
                var last = first + scope.Target.Count;
                if (first < 0 || scope.Target.Count <= 0 || last > boundaries.Length - 1)
                {
                    throw EffectScriptException.ForSubtitleTarget(
                        "The range start and count must specify whole graphemes within the subtitle, starting at index 1.",
                        scope.Line, scope.Column);
                }
                return (boundaries[(int)first], boundaries[(int)last]);
            default:
                throw Error(scope, "Unknown text grouping target.");
        }
    }

    private static void AddKaraoke(EffectScriptScope scope, SubtitleLine subtitle, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        var previousEnd = 0;
        foreach (var segment in subtitle.Karaoke)
        {
            if (segment.Utf16Start < previousEnd || segment.Utf16Length <= 0 ||
                segment.Utf16Length > subtitle.Text.Length - segment.Utf16Start ||
                !boundaries.Contains(segment.Utf16Start) || !boundaries.Contains(segment.Utf16Start + segment.Utf16Length) ||
                segment.Start < MediaTime.Zero || segment.Start >= segment.End)
            {
                throw Error(scope, "Karaoke groups require ordered, non-overlapping whole graphemes and positive time intervals.");
            }
            previousEnd = segment.Utf16Start + segment.Utf16Length;
            if (segment.Utf16Start >= start && previousEnd <= end)
            {
                Add(scope, subtitle.Text, segment.Utf16Start, previousEnd, groups, new(segment.Start, segment.End));
            }
        }
    }

    private static void AddGraphemes(EffectScriptScope scope, string text, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        var last = boundaries.IndexOf(end);
        for (var index = boundaries.IndexOf(start); index < last; index++)
        {
            Add(scope, text, boundaries[index], boundaries[index + 1], groups);
        }
    }

    private static void AddChunks(EffectScriptScope scope, string text, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        foreach (var line in Lines(text, boundaries, start, end))
        {
            var index = boundaries.IndexOf(line.Start);
            var last = boundaries.IndexOf(line.End);
            while (index < last)
            {
                var next = index + Math.Min(scope.Unit.Count, last - index);
                Add(scope, text, boundaries[index], boundaries[next], groups);
                index = next;
            }
        }
    }

    private static void AddWords(EffectScriptScope scope, string text, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        var wordStart = start;
        var last = boundaries.IndexOf(end);
        for (var index = boundaries.IndexOf(start); index < last; index++)
        {
            var first = boundaries[index];
            var next = boundaries[index + 1];
            if (IsWhitespace(text, first, next))
            {
                Add(scope, text, wordStart, first, groups);
                wordStart = next;
            }
        }
        Add(scope, text, wordStart, end, groups);
    }

    private static void AddParagraphs(EffectScriptScope scope, string text, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        var paragraphStart = start;
        var paragraphEnd = start;
        foreach (var line in Lines(text, boundaries, start, end))
        {
            if (IsWhitespace(text, line.Start, line.End))
            {
                Add(scope, text, paragraphStart, paragraphEnd, groups);
                paragraphStart = line.Next;
                paragraphEnd = paragraphStart;
            }
            else
            {
                paragraphEnd = line.End;
            }
        }
        Add(scope, text, paragraphStart, paragraphEnd, groups);
    }

    private static void AddSplit(EffectScriptScope scope, string text, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        var delimiters = scope.Unit.Delimiters.OrderByDescending(delimiter => delimiter.Length).ToArray();
        var groupStart = start;
        var cursor = start;
        while (cursor < end)
        {
            string? match = null;
            foreach (var delimiter in delimiters)
            {
                if (delimiter.Length <= end - cursor && text.AsSpan(cursor, delimiter.Length).SequenceEqual(delimiter.AsSpan()))
                {
                    match = delimiter;
                    break;
                }
            }
            if (match is null)
            {
                cursor++;
                continue;
            }
            var next = cursor + match.Length;
            if (!boundaries.Contains(cursor) || !boundaries.Contains(next))
            {
                throw Error(scope, "A split delimiter match cannot break a grapheme, such as a combining sequence, emoji, or CRLF.");
            }
            AddTrimmed(scope, text, boundaries, groupStart, cursor, groups);
            groupStart = next;
            cursor = next;
        }
        AddTrimmed(scope, text, boundaries, groupStart, end, groups);
    }

    private static void AddTrimmed(EffectScriptScope scope, string text, SubtitleTextBoundaries boundaries,
        int start, int end, ImmutableArray<EffectScriptTextGroup>.Builder groups)
    {
        var first = boundaries.IndexOf(start);
        var last = boundaries.IndexOf(end);
        while (first < last && IsWhitespace(text, boundaries[first], boundaries[first + 1], horizontalOnly: true))
        {
            first++;
        }
        while (first < last && IsWhitespace(text, boundaries[last - 1], boundaries[last], horizontalOnly: true))
        {
            last--;
        }
        Add(scope, text, boundaries[first], boundaries[last], groups);
    }

    private static IEnumerable<(int Start, int End, int Next)> Lines(string text, SubtitleTextBoundaries boundaries,
        int start, int end)
    {
        var lineStart = start;
        var last = boundaries.IndexOf(end);
        for (var index = boundaries.IndexOf(start); index < last; index++)
        {
            var first = boundaries[index];
            var next = boundaries[index + 1];
            if (text[first] == '\n' || next - first == 2 && text[first] == '\r' && text[first + 1] == '\n')
            {
                yield return (lineStart, first, next);
                lineStart = next;
            }
        }
        yield return (lineStart, end, end);
    }

    private static bool IsWhitespace(string text, int start, int end, bool horizontalOnly = false)
    {
        for (var index = start; index < end; index++)
        {
            var character = text[index];
            if (!char.IsWhiteSpace(character) || horizontalOnly &&
                character != '\t' && char.GetUnicodeCategory(character) != UnicodeCategory.SpaceSeparator)
            {
                return false;
            }
        }
        return true;
    }

    private static void Add(EffectScriptScope scope, string text, int start, int end,
        ImmutableArray<EffectScriptTextGroup>.Builder groups, MediaTimeRange? timing = null)
    {
        if (start == end || IsWhitespace(text, start, end))
        {
            return;
        }
        if (groups.Count == MAXIMUM_GROUPS)
        {
            throw Error(scope, $"Text grouping exceeds the budget of {MAXIMUM_GROUPS} ranges per scope.");
        }
        groups.Add(new(start, end - start) { Timing = timing });
    }

    private static EffectScriptException Error(EffectScriptScope scope, string message)
    {
        return new(message, scope.Line, scope.Column);
    }
}
