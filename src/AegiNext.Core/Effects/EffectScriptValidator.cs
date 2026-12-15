using System.Collections.Immutable;
using AegiNext.Core.Timing;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>Verify the structure, dimensions, and resource budgets shared by the script data interface and text parsing.</summary>
public static class EffectScriptValidator
{
    public const int MAXIMUM_SEGMENTS = 128;
    public const int MAXIMUM_KEYFRAMES = 4096;
    public const int MAXIMUM_FIXED_SECONDS = 86400;
    public const int MAXIMUM_SCOPES = 128;

    /// <summary>Verify all time periods; do not parse the base value of the target clip, and do not modify the input.</summary>
    public static void Validate(EffectScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        if (script.Version == 3)
        {
            EffectScriptV3Validator.Validate(script);
            return;
        }
        if (!IsIdentifier(script.Id) || !Enum.IsDefined(script.ShortClipPolicy) || script.Version is not (1 or 2) ||
            script.Segments.IsDefault || script.Scopes.IsDefault)
        {
            throw new EffectScriptException("The script identifier, version, short clip rules, or collection is invalid.");
        }
        var totalSegments = 0;
        var totalKeys = 0;
        if (script.Version == 1)
        {
            if (!script.Scopes.IsEmpty)
            {
                throw new EffectScriptException("Version 1 cannot contain any scope information.");
            }
            ValidateSegments(script.Segments, false, ref totalSegments, ref totalKeys);
            return;
        }
        if (!script.Segments.IsEmpty || script.Scopes.IsEmpty || script.Scopes.Length > MAXIMUM_SCOPES)
        {
            throw new EffectScriptException("Version 2 requires named scopes within the scope limit and forbids legacy top-level segments.");
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scope in script.Scopes)
        {
            if (scope is null)
            {
                throw new EffectScriptException("A scope cannot be null.");
            }
            if (!IsIdentifier(scope.Name) || !names.Add(scope.Name) || scope.Target is null || scope.Unit is null ||
                !Enum.IsDefined(scope.Order) || !Enum.IsDefined(scope.State) ||
                scope.Delay < MediaTime.Zero || scope.Delay > new MediaTime(MAXIMUM_FIXED_SECONDS) ||
                scope.Stagger < MediaTime.Zero || scope.Stagger > new MediaTime(MAXIMUM_FIXED_SECONDS))
            {
                throw new EffectScriptException("The name of the scope, target, group, order, status, or timing parameters is invalid.", scope.Line, scope.Column);
            }
            ValidateTarget(scope.Target, scope.Line, scope.Column);
            ValidateUnit(scope.Unit, scope.Line, scope.Column);
            ValidateSegments(scope.Segments, true, ref totalSegments, ref totalKeys, scope.Line, scope.Column);
        }
    }

    private static void ValidateSegments(ImmutableArray<EffectScriptSegment> segments, bool versionTwo,
        ref int totalSegments, ref int totalKeys, int line = 0, int column = 1)
    {
        if (segments.IsDefaultOrEmpty || segments.Length > MAXIMUM_SEGMENTS ||
            totalSegments > MAXIMUM_SEGMENTS - segments.Length)
        {
            throw new EffectScriptException("The segment collection is invalid or exceeds the total script budget.", line, column);
        }
        totalSegments += segments.Length;
        var names = new HashSet<string>(StringComparer.Ordinal);
        var hasFlex = false;
        var localKeys = 0;
        foreach (var segment in segments)
        {
            if (segment is null)
            {
                throw new EffectScriptException("The time period cannot be empty.");
            }

            if (!IsIdentifier(segment.Name) || !names.Add(segment.Name) || segment.Keyframes.IsDefault)
            {
                throw new EffectScriptException("The name of the time period is invalid, duplicate, or there is a lack of keyframes.", segment.Line, segment.Column);
            }

            if (segment.RepeatCount <= 0 ||
                !versionTwo && (segment.RepeatCount != 1 || segment.PingPong || segment.CycleDuration.HasValue) ||
                segment.FixedDuration.HasValue && segment.CycleDuration.HasValue ||
                !segment.FixedDuration.HasValue && (segment.RepeatCount != 1 || segment.PingPong && !segment.CycleDuration.HasValue) ||
                segment.CycleDuration is { } cycle && (cycle <= MediaTime.Zero || cycle > new MediaTime(MAXIMUM_FIXED_SECONDS)))
            {
                throw new EffectScriptException("The segment has invalid repetition or loop settings. In version 2, repeat applies to fixed segments and cycle applies to flex segments.",
                    segment.Line, segment.Column);
            }

            if (segment.FixedDuration is { } duration)
            {
                if (duration <= MediaTime.Zero || duration > new MediaTime(MAXIMUM_FIXED_SECONDS) || segment.FlexWeight != 0)
                {
                    throw new EffectScriptException("The duration of the fixed segment must be greater than zero and must not exceed 24 hours. Free-weight settings cannot be used simultaneously.", segment.Line, segment.Column);
                }
            }
            else
            {
                hasFlex = true;
                if (segment.FlexWeight <= 0 || segment.FlexWeight > 1000 || decimal.Round(segment.FlexWeight, 6) != segment.FlexWeight)
                {
                    throw new EffectScriptException("The weight of the free segment must be greater than zero, and must not exceed 1000. The value can have up to six decimal places.", segment.Line, segment.Column);
                }
            }

            if (segment.Keyframes.Length > MAXIMUM_KEYFRAMES || totalKeys > MAXIMUM_KEYFRAMES - segment.Keyframes.Length)
            {
                throw new EffectScriptException("The keyframe count exceeds the budget.", segment.Line, segment.Column);
            }
            totalKeys += segment.Keyframes.Length;
            localKeys += segment.Keyframes.Length;

            var previous = new Dictionary<(EffectScriptProperty Property, EffectScriptNodeSelector? Selector), decimal>();
            foreach (var frame in segment.Keyframes)
            {
                if (frame is null || frame.Value is null)
                {
                    throw new EffectScriptException("The keyframe or attribute value cannot be empty.", segment.Line, segment.Column);
                }

                if (!Enum.IsDefined(frame.Property) || !Enum.IsDefined(frame.Interpolation) || frame.Progress is < 0 or > 1 ||
                    decimal.Round(frame.Progress, 6) != frame.Progress || !double.IsFinite(frame.Exponent) || frame.Exponent <= 0)
                {
                    throw new EffectScriptException("The keyframe attributes or interpolation are invalid. The position within the segment should be between 0 and 1, with a maximum of six decimal places.", frame.Line, frame.Column);
                }

                var animationProperty = EffectScriptPropertyMetadata.GetAnimationProperty(frame.Property);
                if (AnimationPropertyMetadata.IsNodeProperty(animationProperty) != frame.NodeSelector.HasValue ||
                    frame.NodeSelector is { } selector &&
                    (selector.ContourNumber is < 1 or > 10000 || selector.NodeNumber is < 1 or > 10000))
                {
                    throw new EffectScriptException("Only mask node properties accept one-based contour and node indices.", frame.Line, frame.Column);
                }

                var target = (frame.Property, frame.NodeSelector);
                if (previous.TryGetValue(target, out var last) ? frame.Progress <= last : frame.Progress != 0)
                {
                    throw new EffectScriptException("The same attribute within a segment must start at position 0, and the positions must increase strictly.", frame.Line, frame.Column);
                }

                previous[target] = frame.Progress;
                var value = frame.Value;
                var expectedKind = AnimationPropertyMetadata.GetValueKind(animationProperty);
                if (!Enum.IsDefined(value.Kind) || (value.Kind == EffectScriptValueKind.BASE ? value.Literal.HasValue :
                    value.Literal is not { } literal || literal.Kind != expectedKind ||
                    Enumerable.Range(0, literal.ComponentCount).Any(component => !double.IsFinite(literal.GetComponent(component)))))
                {
                    throw new EffectScriptException("The property value has the wrong dimensions or is invalid. Position, scale, and shadow offset require two-dimensional vectors. Color requires all four linear rgba components. The base keyword takes no arguments.",
                        frame.Line, frame.Column);
                }

                if (expectedKind == AnimationValueKind.COLOR)
                {
                    if (value.Kind is not (EffectScriptValueKind.ABSOLUTE or EffectScriptValueKind.BASE))
                    {
                        throw new EffectScriptException("Color attributes only support rgba(r, g, b, a) or base values. Offset/factor values are not supported.", frame.Line, frame.Column);
                    }

                    if (value.Literal is { } colorValue && Enumerable.Range(0, 4).Any(component =>
                        colorValue.GetComponent(component) < (component == 3 ? 0 : -65504) ||
                        colorValue.GetComponent(component) > (component == 3 ? 1 : 65504)))
                    {
                        throw new EffectScriptException("For linear rgba, RGB must be within ±65504, and the Alpha value must be between 0 and 1.", frame.Line, frame.Column);
                    }
                }

                if (frame.Property == EffectScriptProperty.PATH_PROGRESS && value.Kind != EffectScriptValueKind.ABSOLUTE)
                {
                    throw new EffectScriptException("The path-progress requires an explicit value between 0 and 1; there is no fixed base value.", frame.Line, frame.Column);
                }
            }

            if (previous.Values.Any(progress => progress != 1))
            {
                throw new EffectScriptException("Every attribute within a segment must end with \"at 1\".", segment.Line, segment.Column);
            }
        }

        if (!hasFlex || localKeys == 0)
        {
            throw new EffectScriptException("The script or scope must contain at least one flex segment and at least one segment with keyframes.", line, column);
        }
    }

    private static void ValidateTarget(EffectScriptTargetSelector target, int line, int column)
    {
        if (!Enum.IsDefined(target.Kind) || target.Start <= 0 || target.Count <= 0 ||
            (long)target.Start + target.Count - 1 > int.MaxValue ||
            target.Kind != EffectScriptTargetKind.RANGE && (target.Start != 1 || target.Count != 1))
        {
            throw new EffectScriptException("The scope target is invalid. A fixed range requires a one-based start and a positive grapheme count.", line, column);
        }
    }

    private static void ValidateUnit(EffectScriptUnit unit, int line, int column)
    {
        if (!Enum.IsDefined(unit.Kind) || unit.Kind == EffectScriptUnitKind.KARAOKE || unit.Count <= 0 || unit.Delimiters.IsDefault ||
            unit.Kind != EffectScriptUnitKind.CHUNK && unit.Count != 1 ||
            (unit.Kind == EffectScriptUnitKind.SPLIT ? unit.Delimiters.IsEmpty : !unit.Delimiters.IsEmpty))
        {
            throw new EffectScriptException("The grouping method, number of blocks, or set of text separators is invalid.", line, column);
        }
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var delimiter in unit.Delimiters)
        {
            if (string.IsNullOrEmpty(delimiter) || !unique.Add(delimiter))
            {
                throw new EffectScriptException("The text separator cannot be empty or duplicate.", line, column);
            }
            try
            {
                ProjectValidator.ValidateText(delimiter);
            }
            catch (InvalidDataException error)
            {
                throw new EffectScriptException("The text separator contains invalid Unicode characters.", line, column, error);
            }
        }
    }

    private static bool IsIdentifier(string? value)
    {
        return value is { Length: > 0 and <= 64 } && char.IsAsciiLetterLower(value[0]) &&
            value.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '.' or '-');
    }
}
