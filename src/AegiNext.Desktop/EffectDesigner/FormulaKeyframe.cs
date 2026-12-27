using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed record FormulaKeyframe(string Progress, string Property, string Value, string Curve)
{
    private static readonly Regex frame = new(
        @"^(?<property>mask-node\(\s*\d+\s*,\s*\d+\s*\)\.[a-z-]+|[a-z-]+)\s+(?<value>.+?)(?:\s+(?<curve>hold|linear|ease-in|ease-out|ease-in-out|power\(.+\)))?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public string Mode => Value switch
    {
        "base" => "base",
        _ when Value.StartsWith("offset(", StringComparison.Ordinal) => "offset",
        _ when Value.StartsWith("factor(", StringComparison.Ordinal) => "factor",
        _ => "absolute"
    };

    public string Interpolation => Curve.Length == 0 ? "linear" : Curve.StartsWith("power(", StringComparison.Ordinal) ? "power" : Curve;

    public string[] Modes => Property == "path-progress" ? ["absolute"] :
        Dimension(Property) == AnimationValueKind.COLOR ? ["base", "absolute"] : ["base", "offset", "factor", "absolute"];

    public string Text => $"at {Progress} {Property} {Value}" + (Curve.Length == 0 ? "" : " " + Curve);

    public static FormulaKeyframe? Read(string line) => Read(line, EffectDesignScript.GetExpressions(line));

    public static FormulaKeyframe? Read(string line, ImmutableArray<EffectScriptFormulaSlot> slots)
    {
        if (slots.IsEmpty || slots[0].Role != "progress")
        {
            return null;
        }
        var progress = slots[0];
        var match = frame.Match(line[(progress.Start + progress.Length)..].Trim());
        var property = match.Groups["property"].Value;
        if (!match.Success || !EffectScriptPropertyMetadata.TryGetProperty(property, out _))
        {
            return null;
        }
        return new(progress.Text, property, match.Groups["value"].Value, match.Groups["curve"].Value);
    }

    public static string PropertyName(string property)
    {
        if (!EffectScriptPropertyMetadata.TryGetProperty(property, out var key))
        {
            return property;
        }
        var animation = EffectScriptPropertyMetadata.GetAnimationProperty(key);
        return AnimationPropertyMetadata.IsMaskProperty(animation) ? property : AnimationPropertyLocalization.Get(animation);
    }

    public FormulaKeyframe SelectProperty(string name)
    {
        var next = this with { Property = name };
        if (next.Modes.Contains(Mode) && (Mode == "base" || Dimension(Property) == Dimension(name)))
        {
            return next;
        }
        return next.SelectMode(next.Modes.Contains(Mode) ? Mode : next.Modes[0]);
    }

    public FormulaKeyframe SelectMode(string mode)
    {
        var one = mode == "factor" || mode == "absolute" && Property is "scale" or "mask-scale" or "opacity" or "font-size";
        var value = Dimension(Property) switch
        {
            AnimationValueKind.VECTOR => one ? "1, 1" : "0, 0",
            AnimationValueKind.COLOR => "rgba(1, 1, 1, 1)",
            _ => one ? "1" : "0"
        };
        return this with
        {
            Value = mode switch
            {
                "base" => "base",
                "absolute" => Dimension(Property) == AnimationValueKind.VECTOR ? $"vec2({value})" : value,
                _ => $"{mode}({value})"
            }
        };
    }

    private static AnimationValueKind Dimension(string property)
    {
        EffectScriptPropertyMetadata.TryGetProperty(property, out var key);
        return AnimationPropertyMetadata.GetValueKind(EffectScriptPropertyMetadata.GetAnimationProperty(key));
    }

    // Only a symmetric, unbound three-key excursion (or its generated plateau) supports a single hold control.
    public static decimal? HoldPercent(EffectDesignNode group)
    {
        var keys = group.Children;
        if (group.VersionId != null || !group.Ports.IsEmpty || keys.Length is not (3 or 4) ||
            keys.Any(n => n.Kind != "at") ||
            Read(keys[0].Text) is not { Progress: "0" } start ||
            Read(keys[^1].Text) is not { Progress: "1" } end ||
            Read(keys[1].Text) is not { } peak ||
            start.Property != end.Property || start.Property != peak.Property || start.Value != end.Value)
        {
            return null;
        }
        if (keys.Length == 3)
        {
            return peak.Progress == "0.5" ? 0 : null;
        }
        if (peak.Curve != "hold" || Read(keys[2].Text) is not { } back || back.Value != peak.Value ||
            back.Property != peak.Property ||
            !decimal.TryParse(peak.Progress, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var before) ||
            !decimal.TryParse(back.Progress, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var after) ||
            before <= 0 || before >= 0.5m || after != 1 - before)
        {
            return null;
        }
        return (after - before) * 100;
    }

    public static EffectDesignNode SetHold(EffectDesignNode group, decimal percent)
    {
        var keys = group.Children;
        var peak = Read(keys[^2].Text)!;
        var before = (100 - percent) / 200;
        var outward = peak with { Progress = before.ToString("G29", CultureInfo.InvariantCulture), Curve = "hold" };
        var inward = peak with { Progress = (1 - before).ToString("G29", CultureInfo.InvariantCulture) };
        var middle = keys[1] with { Text = (percent == 0 ? inward : outward).Text };
        var back = keys.Length == 4 ? keys[2] with { Text = inward.Text } : BlockPalette.Line(inward.Text);
        ImmutableArray<EffectDesignNode> frames = percent == 0
            ? [keys[0], middle, keys[^1]]
            : [keys[0], middle, back, keys[^1]];
        return group with { Children = frames };
    }
}
