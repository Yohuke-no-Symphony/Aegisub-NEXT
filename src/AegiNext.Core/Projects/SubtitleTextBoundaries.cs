using System.Globalization;

namespace AegiNext.Core.Projects;

/// <summary>Index the complete Unicode characters for the UTF-16 boundaries as needed; only retain the source character references and one boundary array.</summary>
public sealed class SubtitleTextBoundaries
{
    private int[]? starts;

    /// <summary>Create a grapheme index that is bound to the source text instance, without immediately scanning the text.</summary>
    public SubtitleTextBoundaries(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Text = text;
    }

    /// <summary>The source text instance corresponding to this index.</summary>
    public string Text { get; }

    /// <summary>The number of boundaries, including those at the end of the text; empty characters also count as a boundary.</summary>
    public int Length => Starts.Length + 1;

    /// <summary>Obtain the UTF-16 boundary based on position; the last boundary is always the text length.</summary>
    public int this[int index]
    {
        get
        {
            var boundaries = Starts;
            if ((uint)index > (uint)boundaries.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            return index == boundaries.Length ? Text.Length : boundaries[index];
        }
    }

    /// <summary>Determine whether the offset is a full grapheme boundary; the starting and ending points of the text do not require indexing.</summary>
    public bool Contains(int offset)
    {
        return offset == 0 || offset == Text.Length ||
            offset > 0 && offset < Text.Length && Array.BinarySearch(Starts, offset) >= 0;
    }

    /// <summary>Return to the boundary position. If not found, return the bitwise complement of the insertion position. This is consistent with binary search.</summary>
    public int IndexOf(int offset)
    {
        var boundaries = Starts;
        if (offset == Text.Length)
        {
            return boundaries.Length;
        }
        if (offset > Text.Length)
        {
            return ~(boundaries.Length + 1);
        }
        return Array.BinarySearch(boundaries, offset);
    }

    private int[] Starts => Volatile.Read(ref starts) ?? Initialize();

    private int[] Initialize()
    {
        var boundaries = StringInfo.ParseCombiningCharacters(Text);
        return Interlocked.CompareExchange(ref starts, boundaries, null) ?? boundaries;
    }
}
