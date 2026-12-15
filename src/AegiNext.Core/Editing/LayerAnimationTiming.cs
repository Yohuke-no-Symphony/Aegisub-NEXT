using System.Collections.Immutable;
using System.Numerics;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Editing;

/// <summary>The content of the trim is preserved, including the clock and curve phase. The operation time is preserved during the transform. All animations are scaled synchronously during the stretch operation.</summary>
public static class LayerAnimationTiming
{
    /// <summary>To obtain the complete signed time range of the clip, the end keyframe can be saved at the right end.</summary>
    public static (MediaTime Minimum, MediaTime Maximum) GetRange(ProjectLayer layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return (layer.AnimationOffset, layer.AnimationOffset + layer.End - layer.Start);
    }

    /// <summary>Limit the editing of a keyframe to within the current clip.</summary>
    public static MediaTime ClampTime(ProjectLayer layer, MediaTime time)
    {
        var (minimum, maximum) = GetRange(layer);
        if (maximum < minimum)
        {
            throw new InvalidOperationException("There is no editable animation time in the clip.");
        }

        return time < minimum ? minimum : time > maximum ? maximum : time;
    }

    /// <summary>Trim the animation time based on the clip, and synchronize the duration of the path content during stretching.</summary>
    public static ProjectLayer Retime(ProjectLayer layer, MediaTime start, MediaTime end, TimelineEditMode mode)
    {
        if (start >= end || !Enum.IsDefined(mode))
        {
            throw new ArgumentException("The layer's time or editing mode is invalid.", nameof(end));
        }

        if (layer.Start == start && layer.End == end)
        {
            return layer;
        }

        var oldDuration = layer.End - layer.Start;
        var newDuration = end - start;
        return Clip(layer with
        {
            Start = start,
            End = end,
            AnimationOffset = mode == TimelineEditMode.CROP ? layer.AnimationOffset + start - layer.Start :
                Scale(layer.AnimationOffset, newDuration, oldDuration),
            Image = mode == TimelineEditMode.CROP && layer.Image is { Playback: { } playback } image
                ? image with { Playback = ImagePlaybackTiming.Crop(playback, start - layer.Start) } : layer.Image,
            Tracks = mode == TimelineEditMode.CROP ? layer.Tracks : layer.Tracks.Select(track => track with
            {
                Keyframes = track.Keyframes.Select(frame => frame with { Time = Scale(frame.Time, newDuration, oldDuration) }).ToImmutableArray(),
                Transforms = track.Transforms.Select(operation => operation with
                {
                    Start = Scale(operation.Start, newDuration, oldDuration),
                    End = Scale(operation.End, newDuration, oldDuration)
                }).ToImmutableArray()
            }).ToImmutableArray(),
            Effects = mode == TimelineEditMode.CROP ? layer.Effects : layer.Effects.Select(instance => instance with
            {
                Start = Scale(instance.Start, newDuration, oldDuration),
                End = Scale(instance.End, newDuration, oldDuration)
            }).ToImmutableArray(),
            MotionPath = mode == TimelineEditMode.STRETCH && layer.MotionPath is { } path
                ? path with { Duration = Scale(path.Duration, newDuration, oldDuration) }
                : layer.MotionPath
        });
    }

    /// <summary>Delete the keyframes of the tracks outside the clips, and retain accurate edge values and curve parameters for the truncated sections.</summary>
    public static ProjectLayer Clip(ProjectLayer layer)
    {
        var (minimum, maximum) = GetRange(layer);
        if (layer.Tracks.IsEmpty && layer.Effects.IsEmpty)
        {
            return layer;
        }
        var tracks = maximum < minimum ? layer.Tracks.Where(track => track.IsOrdered).ToImmutableArray() :
            layer.Tracks.Select(track => AnimationTrackSlicer.Clip(track, minimum, maximum)).ToImmutableArray();
        var effects = layer.Effects.Select(instance => instance with
            {
                Start = instance.Start < minimum ? minimum : instance.Start,
                End = instance.End > maximum ? maximum : instance.End
            }).Where(instance => instance.Start < instance.End).ToImmutableArray();
        return tracks.SequenceEqual(layer.Tracks) && effects.SequenceEqual(layer.Effects) ? layer :
            layer with { Tracks = tracks, Effects = effects };
    }

    /// <summary>Standardize all layers of the old project, while retaining references to the project and unmodified layers.</summary>
    public static ProjectDocument Normalize(ProjectDocument document)
    {
        var layers = NormalizeLayers(document.Layers);
        return layers == document.Layers ? document : document with { Layers = layers };
    }

    private static ImmutableArray<ProjectLayer> NormalizeLayers(ImmutableArray<ProjectLayer> layers)
    {
        ImmutableArray<ProjectLayer>.Builder? changed = null;
        for (var index = 0; index < layers.Length; index++)
        {
            var layer = layers[index];
            var next = Clip(layer);
            if (next != layer)
            {
                changed ??= layers.ToBuilder();
                changed[index] = next;
            }
        }

        return changed?.ToImmutable() ?? layers;
    }

    private static MediaTime Scale(MediaTime time, MediaTime newDuration, MediaTime oldDuration)
    {
        var numerator = (BigInteger)time.Numerator * newDuration.Numerator * oldDuration.Denominator;
        var denominator = (BigInteger)time.Denominator * newDuration.Denominator * oldDuration.Numerator;
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
        return new(checked((long)(numerator / divisor)), checked((long)(denominator / divisor)));
    }
}
