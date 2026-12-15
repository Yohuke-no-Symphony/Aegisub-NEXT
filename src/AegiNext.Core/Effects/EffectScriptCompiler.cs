using System.Collections.Immutable;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

/// <summary>Precisely allocate fixed and free time according to the target clips, resulting in persistent animation tracks.</summary>
public static partial class EffectScriptCompiler
{
    /// <summary>The script was compiled using the target content clock. Using the base values before applying the script resulted in overall failures due to conflicts or out-of-bound values at the shared endpoint.</summary>
    public static ImmutableArray<AnimationTrack> Compile(EffectScript script, ProjectLayer target, SubtitleStyle? subtitleStyle = null,
        AnimationTrackTarget? targetContext = null, SubtitleLine? subtitle = null)
    {
        var compilation = CompileWithCoverage(script, target, subtitleStyle, false, targetContext, subtitle);
        return EffectScriptRotationTracks.Normalize(compilation, target, subtitle).Tracks;
    }

    internal static EffectScriptCompilation CompileWithCoverage(EffectScript script, ProjectLayer target, SubtitleStyle? subtitleStyle,
        bool preserveExistingAnimation, AnimationTrackTarget? targetContext, SubtitleLine? subtitle)
    {
        script = LegacyProjection(script, true);
        EffectScriptValidator.Validate(script);
        ArgumentNullException.ThrowIfNull(target);
        target = EffectScriptRotationTracks.Expand(target, subtitle);
        if (script.Version != 1)
        {
            throw new EffectScriptException("Version 2 will generate subtitle ranges. Please use the CompileTarget interface to retain the complete compilation results.");
        }
        try
        {
            return CompileCore(script, target, subtitleStyle ?? subtitle?.Style, preserveExistingAnimation, targetContext, subtitle);
        }
        catch (OverflowException error)
        {
            throw new EffectScriptException("The precise time of the script exceeds the range represented by rational numbers. Please simplify the duration, weight, or position within the segment.", innerException: error);
        }
    }

    private static EffectScriptCompilation CompileCore(EffectScript script, ProjectLayer target, SubtitleStyle? subtitleStyle,
        bool preserveExistingAnimation, AnimationTrackTarget? targetContext, SubtitleLine? subtitle)
    {
        if (targetContext is { } context)
        {
            try
            {
                SubtitleAnimationTargetValidation.ValidateIdentity(context);
            }
            catch (InvalidDataException error)
            {
                throw new EffectScriptException(error.Message, innerException: error);
            }
            if (context.NodeId.HasValue)
            {
                throw new EffectScriptException("The script context only specifies the text range and visual state. The mask node is determined by the script selector.");
            }
            if ((context.TextRangeId.HasValue || context.State != SubtitleAnimationState.NORMAL) &&
                (target.Kind != LayerKind.SUBTITLE || subtitle is null || target.SubtitleId != subtitle.Id))
            {
                throw new EffectScriptException("Scripts using text ranges or visual states require a target subtitle and its original content.");
            }
        }
        if (target.SubtitleId.HasValue && subtitleStyle is null &&
            script.Segments.Any(segment => segment.Keyframes.Any(frame => frame.Property is EffectScriptProperty.STROKE_WIDTH or EffectScriptProperty.FILL or EffectScriptProperty.STROKE)))
        {
            throw new EffectScriptException("Subtitle color and stroke properties require the original subtitle style.");
        }
        var (origin, end) = LayerAnimationTiming.GetRange(target);
        var duration = end - origin;
        if (duration <= MediaTime.Zero)
        {
            throw new EffectScriptException("There is no time available in the clip where effect can be applied.");
        }

        var fixedTotal = script.Segments.Aggregate(MediaTime.Zero, (total, segment) => total + (segment.FixedDuration ?? MediaTime.Zero));
        var flexTotal = script.Segments.Sum(segment => segment.FlexWeight);
        var compress = duration < fixedTotal;
        if (compress && script.ShortClipPolicy == EffectScriptShortClipPolicy.REJECT)
        {
            throw new EffectScriptException($"The duration of the clip {duration} is less than the total duration of the fixed segment {fixedTotal}. This script cannot be applied.");
        }

        var remaining = compress ? MediaTime.Zero : duration - fixedTotal;
        var tracks = new Dictionary<AnimationTrackTarget, List<Keyframe>>();
        var intervals = ImmutableArray.CreateBuilder<EffectScriptInterval>();
        var existingTargets = preserveExistingAnimation ? target.Tracks.Select(track => track.Target).ToHashSet() : [];
        var cursor = origin;
        foreach (var segment in script.Segments)
        {
            var length = segment.FixedDuration is { } fixedLength
                ? compress ? EffectScriptTiming.Scale(fixedLength, duration, fixedTotal) : fixedLength
                : EffectScriptTiming.Scale(remaining, EffectScriptTiming.Scale(new(1), segment.FlexWeight), EffectScriptTiming.Scale(new(1), flexTotal));
            foreach (var frame in segment.Keyframes)
            {
                var time = cursor + EffectScriptTiming.Scale(length, frame.Progress);
                var animationTarget = ResolveTarget(frame, target, targetContext, subtitle);
                var needsBase = frame.Value.Kind != EffectScriptValueKind.ABSOLUTE ||
                    !tracks.ContainsKey(animationTarget) && time > origin && !existingTargets.Contains(animationTarget);
                Add(tracks, animationTarget, frame, time,
                    ResolveBaseValue(frame, animationTarget, target, subtitleStyle, subtitle, needsBase), origin,
                    existingTargets.Contains(animationTarget));
                if (frame.Progress == 0)
                {
                    intervals.Add(new(animationTarget, cursor, cursor + length, frame.Line, frame.Column));
                }
            }

            cursor += length;
        }

        var compiled = tracks.OrderBy(pair => pair.Key.Property).ThenBy(pair => pair.Key.NodeId)
            .ThenBy(pair => pair.Key.TextRangeId).ThenBy(pair => pair.Key.State).Select(pair =>
        {
            var frames = pair.Value;
            if (frames[^1].Time < end)
            {
                frames[^1] = frames[^1] with { Interpolation = KeyframeInterpolation.HOLD };
                frames.Add(new(end, frames[^1].Value, KeyframeInterpolation.HOLD));
            }

            return new AnimationTrack(pair.Key, frames.ToImmutableArray());
        }).ToImmutableArray();
        return new(compiled, intervals.ToImmutable());
    }

    private static AnimationTrackTarget ResolveTarget(EffectScriptKeyframe frame, ProjectLayer layer,
        AnimationTrackTarget? targetContext, SubtitleLine? subtitle)
    {
        var property = EffectScriptPropertyMetadata.GetAnimationProperty(frame.Property);
        if (AnimationPropertyMetadata.IsSubtitleOnlyProperty(property) &&
            (layer.Kind != LayerKind.SUBTITLE || !layer.SubtitleId.HasValue))
        {
            throw EffectScriptException.ForSubtitleTarget(
                "Subtitle typography, per-channel blur, and shadow properties require a subtitle clip.", frame.Line, frame.Column);
        }
        if (!AnimationPropertyMetadata.IsNodeProperty(property))
        {
            var animationTarget = new AnimationTrackTarget(property, TextRangeId: targetContext?.TextRangeId,
                State: targetContext?.State ?? SubtitleAnimationState.NORMAL);
            if (animationTarget.TextRangeId.HasValue || animationTarget.State != SubtitleAnimationState.NORMAL)
            {
                try
                {
                    SubtitleAnimationTargetValidation.Validate(animationTarget, subtitle, layer.Mask);
                }
                catch (InvalidDataException error)
                {
                    throw new EffectScriptException(error.Message, frame.Line, frame.Column, error);
                }
            }
            return animationTarget;
        }

        if (targetContext is { } context && (context.TextRangeId.HasValue || context.State != SubtitleAnimationState.NORMAL))
        {
            throw new EffectScriptException("Mask properties cannot be applied to text ranges or karaoke visual states.", frame.Line, frame.Column);
        }

        var selector = frame.NodeSelector!.Value;
        if (layer.Mask is not VectorClipMask vector || selector.ContourNumber > vector.Contours.Length ||
            selector.NodeNumber > vector.Contours[selector.ContourNumber - 1].Nodes.Length)
        {
            throw new EffectScriptException($"Node {selector.NodeNumber} does not exist on mask contour {selector.ContourNumber}.", frame.Line, frame.Column);
        }

        return new(property, vector.Contours[selector.ContourNumber - 1].Nodes[selector.NodeNumber - 1].Id);
    }

    private static AnimationValue ResolveBaseValue(EffectScriptKeyframe frame, AnimationTrackTarget animationTarget,
        ProjectLayer layer, SubtitleStyle? subtitleStyle, SubtitleLine? subtitle, bool needsBase)
    {
        if (AnimationPropertyMetadata.IsSubtitleOnlyProperty(animationTarget.Property) && subtitleStyle is null)
        {
            throw new EffectScriptException("Subtitle typography, per-channel blur, and shadow properties require the original subtitle style.", frame.Line, frame.Column);
        }
        if (animationTarget.TextRangeId.HasValue || animationTarget.State != SubtitleAnimationState.NORMAL)
        {
            if (needsBase && !SubtitleAnimationEvaluation.IsBaseValueUniform(layer, subtitle, animationTarget))
            {
                throw new EffectScriptException($"The base value for {frame.Property} is mixed across the target text range. Use a uniform value or an explicit value beginning at the clip start.",
                    frame.Line, frame.Column);
            }
            return SubtitleAnimationEvaluation.GetBaseValue(layer, subtitle, animationTarget);
        }
        if (AnimationPropertyMetadata.IsMaskProperty(animationTarget.Property))
        {
            if (layer.Mask is not { } mask)
            {
                throw new EffectScriptException("The target clip has no mask. The script can animate existing geometry only.", frame.Line, frame.Column);
            }

            try
            {
                return ClipMaskAnimation.GetBaseValue(mask, animationTarget);
            }
            catch (InvalidDataException error)
            {
                throw new EffectScriptException(error.Message, frame.Line, frame.Column, error);
            }
        }

        return animationTarget.Property switch
        {
            AnimationProperty.POSITION => layer.Transform.Position,
            AnimationProperty.SCALE => layer.Transform.Scale,
            AnimationProperty.ROTATION => layer.Transform.Rotation,
            AnimationProperty.ROTATION_X => layer.Transform.RotationX,
            AnimationProperty.ROTATION_Y => layer.Transform.RotationY,
            AnimationProperty.PERSPECTIVE_DISTANCE => layer.Transform.PerspectiveDistance,
            AnimationProperty.OPACITY => layer.Opacity,
            AnimationProperty.BLUR => layer.Blur,
            AnimationProperty.STROKE_WIDTH => subtitleStyle?.StrokeWidth ?? layer.StrokeWidth,
            AnimationProperty.LETTER_SPACING => subtitleStyle!.LetterSpacing,
            AnimationProperty.FILL_BLUR => subtitleStyle!.FillBlur,
            AnimationProperty.STROKE_BLUR => subtitleStyle!.StrokeBlur,
            AnimationProperty.FONT_SIZE => subtitleStyle!.FontSize,
            AnimationProperty.SHADOW_OFFSET => subtitleStyle!.ShadowOffset,
            AnimationProperty.SHADOW_BLUR => subtitleStyle!.ShadowBlur,
            AnimationProperty.SHADOW_COLOR => subtitleStyle!.ShadowColor,
            AnimationProperty.FILL => subtitleStyle?.Fill ?? layer.Fill,
            AnimationProperty.STROKE => subtitleStyle?.Stroke ?? layer.Stroke,
            AnimationProperty.PATH_PROGRESS => 0,
            _ => throw new EffectScriptException("Unknown script attributes.", frame.Line, frame.Column)
        };
    }

    private static double Resolve(EffectScriptValueKind kind, double baseValue, double literal)
    {
        return kind switch
        {
            EffectScriptValueKind.BASE => baseValue,
            EffectScriptValueKind.OFFSET => baseValue + literal,
            EffectScriptValueKind.FACTOR => baseValue * literal,
            _ => literal
        };
    }

    private static void Add(Dictionary<AnimationTrackTarget, List<Keyframe>> tracks, AnimationTrackTarget target,
        EffectScriptKeyframe source, MediaTime time, AnimationValue baseValue, MediaTime origin, bool preserveUnmentionedTime,
        bool reverse = false)
    {
        var value = ResolveValue(source, target, baseValue);
        if (!tracks.TryGetValue(target, out var frames))
        {
            frames = [];
            tracks.Add(target, frames);
            if (time > origin)
            {
                frames.Add(new(origin, baseValue, KeyframeInterpolation.HOLD));
            }
        }

        var key = new Keyframe(time, value, source.Interpolation) { Exponent = source.Exponent, Reverse = reverse };
        if (frames.Count > 0 && frames[^1].Time == time)
        {
            if (!frames[^1].Value.Equals(value))
            {
                throw new EffectScriptException($"{source.Property} has different values at a shared endpoint. Even a zero-duration segment cannot introduce a jump.", source.Line, source.Column);
            }

            frames[^1] = key;
        }
        else
        {
            if (source.Progress == 0 && frames.Count > 0)
            {
                if (!preserveUnmentionedTime && !frames[^1].Value.Equals(value))
                {
                    throw new EffectScriptException($"{source.Property} has a discontinuity after an undeclared interval. Declare consecutive keyframes explicitly.", source.Line, source.Column);
                }

                frames[^1] = frames[^1] with { Interpolation = KeyframeInterpolation.HOLD, Reverse = false };
            }

            frames.Add(key);
        }
    }

    private static AnimationValue ResolveValue(EffectScriptKeyframe source, AnimationTrackTarget target, AnimationValue baseValue)
    {
        var value = baseValue;
        if (source.Value.Kind != EffectScriptValueKind.BASE)
        {
            var literal = source.Value.Literal!.Value;
            for (var component = 0; component < value.ComponentCount; component++)
            {
                value = value.WithComponent(component, Resolve(source.Value.Kind, baseValue.GetComponent(component), literal.GetComponent(component)));
            }
        }

        for (var component = 0; component < value.ComponentCount; component++)
        {
            var number = value.GetComponent(component);
            if (!double.IsFinite(number) || number < AnimationPropertyMetadata.GetMinimum(target.Property, component) ||
                number > AnimationPropertyMetadata.GetMaximum(target.Property, component))
            {
                throw new EffectScriptException($"The evaluation result of {source.Property} exceeds the allowed range for this project.", source.Line, source.Column);
            }
        }

        return value;
    }
}
