using System.Collections.Immutable;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Editing;

internal readonly record struct EffectKaraokeTimingKey(bool Enabled, ImmutableArray<KaraokeSegment> Groups)
{
    public bool Equals(EffectKaraokeTimingKey other)
    {
        if (Enabled != other.Enabled)
        {
            return false;
        }
        if (Groups == other.Groups)
        {
            return true;
        }
        var left = Groups.AsSpan();
        var right = other.Groups.AsSpan();
        if (left.Length != right.Length)
        {
            return false;
        }
        for (var index = 0; index < left.Length; index++)
        {
            if (Timing(left[index]) != Timing(right[index]))
            {
                return false;
            }
        }
        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Enabled);
        foreach (var group in Groups.AsSpan())
        {
            hash.Add(Timing(group));
        }
        return hash.ToHashCode();
    }

    private static (int, int, MediaTime, MediaTime) Timing(KaraokeSegment group) =>
        (group.Utf16Start, group.Utf16Length, group.Start, group.End);
}
