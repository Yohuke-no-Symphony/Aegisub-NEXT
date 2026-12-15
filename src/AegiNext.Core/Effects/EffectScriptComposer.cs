using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>Compose animations based on the complete property ranges actually declared in the script, while retaining the existing curves for those ranges that are not explicitly stated.</summary>
public static class EffectScriptComposer
{
    /// <summary>Compile and compose all the tracks of the target; discontinuous joining, ordered targets, or failure due to exceeding the budget will result in overall failure. Do not modify the input.</summary>
    public static ImmutableArray<AnimationTrack> Compose(EffectScript script, ProjectLayer target, SubtitleStyle? subtitleStyle = null,
        AnimationTrackTarget? targetContext = null, SubtitleLine? subtitle = null)
    {
        var source = target;
        target = EffectScriptRotationTracks.Expand(target, subtitle);
        var compilation = EffectScriptCompiler.CompileWithCoverage(script, target, subtitleStyle, true, targetContext, subtitle);
        var tracks = ComposeCompilation(compilation, target);
        return EffectScriptRotationTracks.Normalize(compilation with { Tracks = tracks }, source, subtitle).Tracks;
    }

    /// <summary>Compose the complete target result, retain the undeclared existing animations, and synchronize the returned subtitle range.</summary>
    public static EffectScriptCompilation ComposeTarget(EffectScript script, ProjectLayer target, SubtitleStyle? subtitleStyle = null,
        AnimationTrackTarget? targetContext = null, SubtitleLine? subtitle = null)
    {
        var source = target;
        target = EffectScriptRotationTracks.Expand(target, subtitle);
        var compilation = EffectScriptCompiler.CompileTarget(script, target, subtitleStyle, true, targetContext, subtitle);
        var prepared = compilation.PreparedLayer ?? target;
        var tracks = ComposeCompilation(compilation, prepared);
        EffectScriptCompiler.ValidateScopedTrackBudget(tracks);
        return EffectScriptRotationTracks.Normalize(compilation with { Tracks = tracks, PreparedLayer = prepared }, source, subtitle);
    }

    internal static ImmutableArray<AnimationTrack> ComposeCompilation(EffectScriptCompilation compilation, ProjectLayer target)
    {
        try
        {
            var (minimum, maximum) = LayerAnimationTiming.GetRange(target);
            var original = target.Tracks.ToDictionary(track => track.Target);
            var intervals = compilation.Intervals.ToLookup(interval => interval.Target);
            foreach (var added in compilation.Tracks)
            {
                if (!original.TryGetValue(added.Target, out var existing))
                {
                    original.Add(added.Target, added);
                    continue;
                }

                if (existing.IsOrdered)
                {
                    throw new EffectScriptException("The target track uses ordered transforms; please explicitly clear this track before applying the keyframe script.");
                }

                original[added.Target] = Merge(existing, added, intervals[added.Target], minimum, maximum);
            }

            var result = original.Values.OrderBy(track => track.Target.Property).ThenBy(track => track.Target.NodeId)
                .ThenBy(track => track.Target.TextRangeId).ThenBy(track => track.Target.State).ToImmutableArray();
            return result.SequenceEqual(target.Tracks) ? target.Tracks : result;
        }
        catch (OverflowException error)
        {
            throw new EffectScriptException("The precise timing of the composed animation exceeds the range represented by rational numbers.", innerException: error);
        }
    }

    private static AnimationTrack Merge(AnimationTrack existing, AnimationTrack added, IEnumerable<EffectScriptInterval> intervals,
        MediaTime minimum, MediaTime maximum)
    {
        var ranges = new List<EffectScriptInterval>();
        foreach (var interval in intervals.OrderBy(interval => interval.Start))
        {
            if (ranges.Count > 0 && interval.Start <= ranges[^1].End)
            {
                var previous = ranges[^1];
                ranges[^1] = previous with { End = interval.End > previous.End ? interval.End : previous.End };
            }
            else
            {
                ranges.Add(interval);
            }
        }

        if (existing.ColorSpace != added.ColorSpace)
        {
            if (ranges.Count == 1 && ranges[0].Start == minimum && ranges[0].End == maximum)
            {
                return added;
            }
            var interval = ranges[0];
            throw new EffectScriptException("The script uses linear RGB, and the existing track uses a different color space. A partial replacement cannot preserve both interpolation modes. Replace the full duration or clear the target track.",
                interval.Line, interval.Column);
        }

        var frames = ImmutableArray.CreateBuilder<Keyframe>();
        var cursor = minimum;
        foreach (var interval in ranges)
        {
            if (interval.Start > minimum || interval.Start == interval.End)
            {
                RequireContinuous(existing, added, interval.Start, interval);
            }

            if (interval.End < maximum)
            {
                RequireContinuous(existing, added, interval.End, interval);
            }

            if (interval.Start == interval.End)
            {
                continue;
            }

            if (cursor < interval.Start)
            {
                Append(frames, AnimationTrackSlicer.Slice(existing, cursor, interval.Start));
            }

            Append(frames, AnimationTrackSlicer.Slice(added, interval.Start, interval.End));
            cursor = interval.End;
        }

        if (frames.Count == 0)
        {
            return existing;
        }

        if (cursor < maximum)
        {
            Append(frames, AnimationTrackSlicer.Slice(existing, cursor, maximum));
        }

        var combined = frames.ToImmutable();
        var budgetProperty = EffectScriptRotationTracks.CanonicalTarget(existing.Target).Property;
        if (combined.Length > AnimationPropertyMetadata.GetMaximumTrackEntries(budgetProperty))
        {
            throw new EffectScriptException("The composed property track exceeds the component time union budget.");
        }

        return SameKeyframes(existing.Keyframes, combined) ? existing : existing with { Keyframes = combined };
    }

    private static void RequireContinuous(AnimationTrack existing, AnimationTrack added, MediaTime time, EffectScriptInterval interval)
    {
        if (!SceneEvaluator.EvaluateTrack(existing, time).Equals(SceneEvaluator.EvaluateTrack(added, time)))
        {
            throw new EffectScriptException($"The value of {interval.Target.Property} at {time} does not match the existing animation at the join. Adjust the preset endpoints or clear the target track.",
                interval.Line, interval.Column);
        }
    }

    private static void Append(ImmutableArray<Keyframe>.Builder frames, AnimationTrack slice)
    {
        foreach (var frame in slice.Keyframes)
        {
            if (frames.Count > 0 && frames[^1].Time == frame.Time)
            {
                frames[^1] = frame;
            }
            else
            {
                frames.Add(frame);
            }
        }
    }

    private static bool SameKeyframes(ImmutableArray<Keyframe> first, ImmutableArray<Keyframe> second)
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var a = first[index];
            var b = second[index];
            if (a.Time != b.Time || a.Value != b.Value || a.Interpolation != b.Interpolation ||
                a.CurveStart != b.CurveStart || a.CurveEnd != b.CurveEnd || a.Exponent != b.Exponent || a.Reverse != b.Reverse ||
                !a.ComponentCurves.SequenceEqual(b.ComponentCurves))
            {
                return false;
            }
        }

        return true;
    }
}
