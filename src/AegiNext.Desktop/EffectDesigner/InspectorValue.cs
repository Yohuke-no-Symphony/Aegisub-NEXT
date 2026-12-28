using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.EffectDesigner;

internal static class InspectorValue
{
    internal static IReadOnlyDictionary<string, EffectScriptParameterValue> Parameters(EffectDesignDocument work)
    {
        var result = new Dictionary<string, EffectScriptParameterValue>(StringComparer.Ordinal);
        foreach (var node in work.Nodes.Where(n => n.Kind == "var"))
        {
            var name = BlockFields.Identifier(node with { Text = node.Text.TrimStart() });
            var slots = EffectDesignScript.GetExpressions(node.Text);
            if (!name.Success || slots is not [{ Role: "default" }, ..])
            {
                continue;
            }
            try
            {
                result.TryAdd(name.Value, EffectScriptParameterValue.Parse(slots[0].Text));
            }
            catch (EffectScriptException)
            {
                // An unfinished declaration must not hide the other parameters in the design.
            }
        }
        return result;
    }

    internal static EffectScriptParameterKind? ExpectedKind(EffectDesignNode node,
        ImmutableArray<EffectScriptFormulaSlot> slots, int index)
    {
        if (node.Kind == "var" || index < 0 || index >= slots.Length)
        {
            return null;
        }
        var slot = slots[index];
        return slot.Role switch
        {
            "condition" => EffectScriptParameterKind.BOOLEAN,
            "delay" or "stagger" or "duration" or "cycle" => EffectScriptParameterKind.DURATION,
            "progress" or "exponent" or "start" or "stop" or "step" or "count" or "weight" or "repeat"
                => EffectScriptParameterKind.NUMBER,
            "unit" when node.Text.AsSpan(0, slot.Start).TrimEnd().EndsWith("chunk(", StringComparison.Ordinal)
                => EffectScriptParameterKind.NUMBER,
            "target" or "unit" or "order" or "state" => EffectScriptParameterKind.STRING,
            // factor(x, y) exposes two numbers. factor(scale) takes a single vector.
            "value" when slots.Count(s => s.Role == "value") > 1 => EffectScriptParameterKind.NUMBER,
            "value" => KeyframeKind(FormulaKeyframe.Read(node.Text, slots), slot),
            _ => null
        };
    }

    private static EffectScriptParameterKind? KeyframeKind(FormulaKeyframe? frame, EffectScriptFormulaSlot slot)
    {
        if (frame == null || !EffectScriptPropertyMetadata.TryGetProperty(frame.Property, out var property))
        {
            return null;
        }
        if (property == EffectScriptProperty.ROTATION && BlockFields.Components(slot).Length == 3)
        {
            return EffectScriptParameterKind.VECTOR3;
        }
        return AnimationPropertyMetadata.GetValueKind(EffectScriptPropertyMetadata.GetAnimationProperty(property)) switch
        {
            AnimationValueKind.VECTOR => EffectScriptParameterKind.VECTOR2,
            AnimationValueKind.VECTOR3 => EffectScriptParameterKind.VECTOR3,
            AnimationValueKind.COLOR => EffectScriptParameterKind.COLOR,
            _ => EffectScriptParameterKind.NUMBER
        };
    }

    internal static bool IsPercentage(EffectDesignNode node, EffectScriptFormulaSlot slot) =>
        slot.Role == "progress" || slot.Role == "value" && FormulaKeyframe.Read(node.Text) is
        {
            Property: "scale" or "mask-scale" or "opacity", Mode: "factor" or "absolute"
        };

    internal static bool TryFormatPercent(string source, out string display)
    {
        display = "";
        if (!TryLiteral(source, out var value) || value < decimal.MinValue / 100m || value > decimal.MaxValue / 100m)
        {
            return false;
        }
        display = (value * 100m).ToString("0.############################", CultureInfo.CurrentCulture);
        return true;
    }

    internal static bool TryParsePercent(string display, out string source)
    {
        source = "";
        var format = CultureInfo.CurrentCulture.NumberFormat;
        var text = display.Replace(format.NumberDecimalSeparator, ".", StringComparison.Ordinal)
            .Replace(format.NegativeSign, "-", StringComparison.Ordinal);
        if (!TryLiteral(text, out var percent) || percent / 100m * 100m != percent)
        {
            return false;
        }
        source = (percent / 100m).ToString("G29", CultureInfo.InvariantCulture);
        return true;
    }

    private static bool TryLiteral(string text, out decimal value)
    {
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return false;
        }
        try
        {
            // TryParse can silently round long literals. The DSL checks the exact rational value.
            return EffectScriptParameterValue.Parse(text).Number == value;
        }
        catch (EffectScriptException)
        {
            return false;
        }
    }
}
