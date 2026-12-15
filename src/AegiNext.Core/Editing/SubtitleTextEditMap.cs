using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>Using complete grapheme boundaries to map text replacements for both the before and after offsets, allowing for editing and format exchange sharing.</summary>
public sealed class SubtitleTextEditMap
{
    /// <summary>Create mappings for replacements within the specified UTF-16 range; incomplete grapheme ranges and invalid replacement texts are rejected.</summary>
    public SubtitleTextEditMap(string text, int start, int length, string replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        OldBoundaries = Boundaries(text);
        ValidateRange(text, OldBoundaries, start, length);
        try
        {
            ProjectValidator.ValidateText(replacement);
        }
        catch (InvalidDataException exception)
        {
            throw new ArgumentException("Replacement text contains invalid Unicode or a null character.", nameof(replacement), exception);
        }
        Text = string.Concat(text.AsSpan(0, start), replacement, text.AsSpan(start + length));
        NewBoundaries = Boundaries(Text);
        Delta = replacement.Length - length;
        OriginalStart = start;
        OriginalEnd = start + length;
        OriginalNewEnd = start + replacement.Length;
        var oldStart = start;
        var oldEnd = start + length;
        while (NewBoundaries.IndexOf(oldStart) < 0)
        {
            oldStart = OldBoundaries[OldBoundaries.IndexOf(oldStart) - 1];
        }
        while (NewBoundaries.IndexOf(oldEnd + Delta) < 0)
        {
            oldEnd = OldBoundaries[OldBoundaries.IndexOf(oldEnd) + 1];
        }
        OldStart = oldStart;
        OldEnd = oldEnd;
        NewStart = oldStart;
        NewEnd = oldEnd + Delta;
        OldStartIndex = OldBoundaries.IndexOf(OldStart);
        NewStartIndex = NewBoundaries.IndexOf(NewStart);
        OldCount = OldBoundaries.IndexOf(OldEnd) - OldStartIndex;
        NewCount = NewBoundaries.IndexOf(NewEnd) - NewStartIndex;
    }

    public string Text { get; }
    public SubtitleTextBoundaries OldBoundaries { get; }
    public SubtitleTextBoundaries NewBoundaries { get; }
    public int Delta { get; }
    public int OldStart { get; }
    public int OldEnd { get; }
    public int NewStart { get; }
    public int NewEnd { get; }
    public int OldCount { get; }
    public int NewCount { get; }
    public int OriginalStart { get; }
    public int OriginalEnd { get; }
    public int OriginalNewEnd { get; }
    private int OldStartIndex { get; }
    private int NewStartIndex { get; }

    /// <summary>Mapping of old grapheme boundaries; Indexing can only be retained when the number of graphemes within the affected range is equal.</summary>
    public int MapBoundary(int offset)
    {
        if (offset <= OldStart)
        {
            return offset;
        }
        if (offset >= OldEnd)
        {
            return offset + Delta;
        }
        if (OldCount != NewCount)
        {
            throw new InvalidOperationException("Within the affected range, the original index mapping cannot be used.");
        }
        return NewBoundaries[NewStartIndex + OldBoundaries.IndexOf(offset) - OldStartIndex];
    }

    /// <summary>Find the offset of the old character that inherits from the new grapheme, and insert the last grapheme at the end.</summary>
    public int StyleSourceOffset(int offset)
    {
        if (offset < NewStart)
        {
            return offset;
        }
        if (offset >= NewEnd)
        {
            return offset - Delta;
        }
        if (OldCount == NewCount)
        {
            return OldBoundaries[OldStartIndex + NewBoundaries.IndexOf(offset) - NewStartIndex];
        }
        if (offset < OriginalStart)
        {
            return offset;
        }
        if (offset >= OriginalNewEnd)
        {
            return offset - Delta;
        }
        return OriginalStart == OldBoundaries[^1] && OriginalStart > 0 ? OldBoundaries[^2] : OriginalStart;
    }

    /// <summary>Construct a complete grapheme boundary that includes the trailing offset.</summary>
    public static SubtitleTextBoundaries Boundaries(string text)
    {
        return new(text);
    }

    /// <summary>By retaining common grapheme prefixes and suffixes, a single interval mapping is created for the variations between the two sets of texts.</summary>
    public static SubtitleTextEditMap Between(string original, string edited)
    {
        var previous = Boundaries(original);
        var next = Boundaries(edited);
        var prefix = 0;
        while (prefix < previous.Length - 1 && prefix < next.Length - 1 &&
            original.AsSpan(previous[prefix], previous[prefix + 1] - previous[prefix])
                .SequenceEqual(edited.AsSpan(next[prefix], next[prefix + 1] - next[prefix])))
        {
            prefix++;
        }

        var previousEnd = previous.Length - 1;
        var nextEnd = next.Length - 1;
        while (previousEnd > prefix && nextEnd > prefix &&
            original.AsSpan(previous[previousEnd - 1], previous[previousEnd] - previous[previousEnd - 1])
                .SequenceEqual(edited.AsSpan(next[nextEnd - 1], next[nextEnd] - next[nextEnd - 1])))
        {
            previousEnd--;
            nextEnd--;
        }

        return new(original, previous[prefix], previous[previousEnd] - previous[prefix], edited[next[prefix]..next[nextEnd]]);
    }

    /// <summary>Verified that the range of UTF-16 lies within the text, with the start and end occurring at full grapheme boundaries.</summary>
    public static void ValidateRange(string text, SubtitleTextBoundaries boundaries, int start, int length)
    {
        if (start < 0 || length < 0 || (long)start + length > text.Length ||
            !boundaries.Contains(start) || !boundaries.Contains(start + length))
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The editing range must be within the boundaries of complete graphemes.");
        }
    }
}
