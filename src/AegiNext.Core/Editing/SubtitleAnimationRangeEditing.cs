using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>Grapheme remapping, identity copying, and source cleanup within the text animation range. No edit transactions are committed.</summary>
public static class SubtitleAnimationRangeEditing
{
    /// <summary>Rescale the mapping range based on text changes, maintain the order of coverage and identities, and remove those instances that have lost their parent scope.</summary>
    public static ImmutableArray<SubtitleAnimationRange> Remap(ImmutableArray<SubtitleAnimationRange> ranges, SubtitleTextEditMap map)
    {
        if (ranges.IsEmpty)
        {
            return ranges;
        }

        var sources = new int[map.NewBoundaries.Length - 1];
        for (var index = 0; index < sources.Length; index++)
        {
            sources[index] = map.StyleSourceOffset(map.NewBoundaries[index]);
        }

        var result = ImmutableArray.CreateBuilder<SubtitleAnimationRange>(ranges.Length);
        foreach (var range in ranges)
        {
            var first = LowerBound(sources, range.Utf16Start);
            var end = LowerBound(sources, checked(range.Utf16Start + range.Utf16Length));
            if (end > first)
            {
                result.Add(range with
                {
                    Utf16Start = map.NewBoundaries[first],
                    Utf16Length = map.NewBoundaries[end] - map.NewBoundaries[first]
                });
            }
        }

        var remapped = PruneOrphanedOrigins(result.ToImmutable());
        return remapped.SequenceEqual(ranges) ? ranges : remapped;
    }

    /// <summary>When the text changes and the caller does not modify the animation range, the range is updated according to the original grapheme style.</summary>
    public static SubtitleLine RemapTextChange(SubtitleLine original, SubtitleLine edited)
    {
        if (original.Text == edited.Text || original.AnimationRanges.IsEmpty ||
            !original.AnimationRanges.SequenceEqual(edited.AnimationRanges))
        {
            return edited;
        }

        return edited with { AnimationRanges = Remap(original.AnimationRanges, SubtitleTextEditMap.Between(original.Text, edited.Text)) };
    }

    /// <summary>Capture the range on one side of the segmentation point; the right side is mapped using rangeIds to determine the range and the identity of the parent source.</summary>
    public static ImmutableArray<SubtitleAnimationRange> Split(ImmutableArray<SubtitleAnimationRange> ranges, int offset,
        bool right, IReadOnlyDictionary<Guid, Guid>? rangeIds = null)
    {
        var result = ImmutableArray.CreateBuilder<SubtitleAnimationRange>();
        foreach (var range in ranges)
        {
            var first = right ? Math.Max(offset, range.Utf16Start) : range.Utf16Start;
            var end = right ? checked(range.Utf16Start + range.Utf16Length) : Math.Min(offset, checked(range.Utf16Start + range.Utf16Length));
            if (end > first)
            {
                result.Add(range with
                {
                    Id = right ? rangeIds![range.Id] : range.Id,
                    GeneratedOrigin = right ? RemapOrigin(range.GeneratedOrigin, rangeIds!) : range.GeneratedOrigin,
                    Utf16Start = right ? first - offset : first,
                    Utf16Length = end - first
                });
            }
        }

        return PruneOrphanedOrigins(result.ToImmutable());
    }

    /// <summary>Map the replication scope and its parent source according to the specified identities. Also, adjust the text offset accordingly.</summary>
    public static ImmutableArray<SubtitleAnimationRange> Clone(ImmutableArray<SubtitleAnimationRange> ranges,
        IReadOnlyDictionary<Guid, Guid> rangeIds, int textOffset = 0)
    {
        return ranges.Select(range => range with
        {
            Id = rangeIds[range.Id],
            Utf16Start = checked(range.Utf16Start + textOffset),
            GeneratedOrigin = RemapOrigin(range.GeneratedOrigin, rangeIds)
        }).ToImmutableArray();
    }

    /// <summary>Recursively removes the generated ranges that lack a parent range, while maintaining the order of the remaining ranges.</summary>
    public static ImmutableArray<SubtitleAnimationRange> PruneOrphanedOrigins(ImmutableArray<SubtitleAnimationRange> ranges)
    {
        var current = ranges;
        while (!current.IsEmpty)
        {
            var knownIds = current.Select(range => range.Id).ToHashSet();
            var retained = current.Where(range => range.GeneratedOrigin?.ParentRangeId is not { } parentId ||
                knownIds.Contains(parentId)).ToImmutableArray();
            if (retained.Length == current.Length)
            {
                return current;
            }
            current = retained;
        }
        return current;
    }

    private static SubtitleAnimationRangeOrigin? RemapOrigin(SubtitleAnimationRangeOrigin? origin,
        IReadOnlyDictionary<Guid, Guid> rangeIds)
    {
        return origin?.ParentRangeId is { } parentId && rangeIds.TryGetValue(parentId, out var replacement)
            ? origin with { ParentRangeId = replacement } : origin;
    }

    /// <summary>Clear the animation tracks for the text range that have been deleted. Keep the track for the entire sentence and the tracks for the valid range.</summary>
    public static ProjectLayer PruneTargets(ProjectLayer layer, SubtitleLine line)
    {
        if (!layer.Tracks.Any(track => track.Target.TextRangeId.HasValue))
        {
            return layer;
        }

        var rangeIds = line.AnimationRanges.Select(range => range.Id).ToHashSet();
        var tracks = layer.Tracks.Where(track => track.Target.TextRangeId is not { } id || rangeIds.Contains(id)).ToImmutableArray();
        return tracks.SequenceEqual(layer.Tracks) ? layer : layer with { Tracks = tracks };
    }

    private static int LowerBound(int[] sources, int offset)
    {
        var first = 0;
        var end = sources.Length;
        while (first < end)
        {
            var middle = first + (end - first) / 2;
            if (sources[middle] < offset)
            {
                first = middle + 1;
            }
            else
            {
                end = middle;
            }
        }

        return first;
    }
}
