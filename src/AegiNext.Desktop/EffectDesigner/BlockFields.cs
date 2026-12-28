using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.EffectDesigner;

/// <summary>Editable parts of one v3 line shared by the canvas and the inspector.</summary>
internal static class BlockFields
{
    private static readonly string[] segmentNames = ["enter", "stay", "exit"];
    private static readonly Regex identifier = new(@"^\S+\s+""?(?<id>[A-Za-z0-9._-]+)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex returns = new(@"\s+pingpong(?:\s|$)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Dictionary<string, string> defaults = new(StringComparer.Ordinal)
    {
        ["number"] = "0", ["duration"] = "100ms", ["boolean"] = "true", ["string"] = "\"\"",
        ["vector2"] = "vec2(0, 0)", ["vector3"] = "vec3(0, 0, 0)", ["color"] = "rgba(1, 1, 1, 1)"
    };

    public static BlockField[] Read(EffectDesignNode node, bool karaokeVariable = false)
    {
        if (node.Kind == "group" || string.IsNullOrWhiteSpace(node.Text))
        {
            return [];
        }
        var text = node.Text;
        if (text.Contains('#') || text.AsSpan().Trim().Length != text.Length)
        {
            // Preserve the author's indentation and trailing comment even while a raw line is being edited.
            string line;
            try
            {
                line = EffectScriptLanguage.GetDirective(text, 1);
            }
            catch (EffectScriptException)
            {
                return [];
            }
            if (line.Length != text.Length)
            {
                var offset = text.Length - text.TrimStart().Length;
                var fields = Read(node with { Text = line }, karaokeVariable);
                return [.. fields.Select(f => f with
                {
                    Replace = value => string.Concat(text.AsSpan(0, offset), f.Replace(value), text.AsSpan(offset + line.Length))
                })];
            }
        }

        var space = text.IndexOf(' ');
        if (space < 0 || !text.AsSpan(0, space).SequenceEqual(node.Kind))
        {
            return [];
        }

        var result = new List<BlockField>();
        var start = space + 1;
        if (node.Kind is "effect" or "var" or "for" or "scope" or "segment")
        {
            var id = Identifier(node);
            if (!id.Success)
            {
                return [];
            }
            string Rename(string value) => text.Remove(id.Index, id.Length).Insert(id.Index, value);
            result.Add(node.Kind == "segment" ? SegmentName(id.Value, Rename) : Input("name", id.Value, Rename));
            start = id.Index + id.Length;
        }

        var body = text[start..].TrimStart();
        var slots = EffectDesignScript.GetExpressions(text);
        switch (node.Kind)
        {
            case "short-clip":
                result.Add(Choice("policy", body, ["compress", "reject"], value => "short-clip " + value));
                break;
            case "order":
                Field(["forward", "reverse"], "forward");
                break;
            case "state":
                Field(["normal", "active", "inactive"], "normal");
                break;
            case "unit":
                Field(["group", "grapheme", "word", "line", "paragraph", "karaoke", "chunk", "split"], "grapheme");
                break;
            case "scope":
                Field(["current", "subtitle", "range"], "current");
                break;
            case "segment" when slots.Length > 0:
                Segment(result, text, slots);
                break;
            case "for" when slots.Length is 2 or 3 && text.EndsWith(')'):
                result.Add(Expression(text, slots[0]));
                result.Add(Expression(text, slots[1]));
                var end = slots[1].Start + slots[1].Length;
                result.Add(Optional("step", slots.Length == 3 ? slots[2].Text : "", value =>
                    value.Length == 0 ? text[..end] + ")" :
                    slots.Length == 3 ? slots[2].Replace(text, value) : text[..end] + ", " + value + ")"));
                break;
            case "at" when FormulaKeyframe.Read(text, slots) is { } frame:
                Keyframe(result, text, slots, frame);
                break;
            case "var" when slots.Length > 0 && slots[0].Role == "default":
                Variable(result, text, slots);
                break;
            default:
                foreach (var slot in slots)
                {
                    result.Add(Expression(text, slot));
                }
                break;
        }
        return [.. result];

        void Field(string[] options, string literal)
        {
            var kind = node.Kind;
            var key = kind == "scope" ? "target" : kind;
            var current = body.IndexOf('(') is var open && open > 0 ? body[..open] : body;
            if (kind == "unit" && body == "\"karaoke\"")
            {
                current = "karaoke";
            }
            else if (!options.Contains(current) || current == "karaoke" && karaokeVariable)
            {
                current = "formula";
            }
            var prefix = text[..(text.Length - body.Length)];
            result.Add(Choice(key, current, [.. options, "formula"], choice =>
                choice == current ? text : prefix + (choice switch
                {
                    "chunk" => "chunk(2)",
                    "split" => "split(\" \")",
                    "range" => "range(1, 1)",
                    "karaoke" when karaokeVariable => "\"karaoke\"",
                    "formula" => "\"" + literal + "\"",
                    _ => choice
                })));
            if (current == "formula" && !slots.IsEmpty)
            {
                result.Add(Expression(text, slots[0], "formula"));
            }
            else if (current is "chunk" or "split" or "range")
            {
                for (var index = 0; index < slots.Length; index++)
                {
                    var slot = slots[index];
                    var role = current switch
                    {
                        "chunk" => "count",
                        "split" => "unit" + (index + 1).ToString(CultureInfo.InvariantCulture),
                        _ => slot.Role
                    };
                    result.Add(Expression(text, slot, role, current == "chunk" ? FieldLabel("count") : null));
                }
            }
        }
    }

    private static BlockField SegmentName(string name, Func<string, string> rename)
    {
        string[] options = segmentNames.Contains(name) ? [.. segmentNames, ""] : [.. segmentNames, name, ""];
        return Choice("name", name, options, rename, value => value switch
        {
            "" => ChoiceLabel("custom"),
            _ when segmentNames.Contains(value) => ChoiceLabel(value),
            _ => value
        });
    }

    private static void Segment(List<BlockField> result, string text, ImmutableArray<EffectScriptFormulaSlot> slots)
    {
        var name = result[0].Value;
        var mode = slots[0].Role == "duration" ? "fixed" : "flex";
        var modifier = mode == "fixed" ? "repeat" : "cycle";
        var pingpong = returns.IsMatch(text);
        var extra = slots.FirstOrDefault(s => s.Role == modifier).Text ?? "";
        result.Add(Choice("time", mode, ["fixed", "flex"], target =>
            target == mode ? text : Build(target, "", pingpong)));
        result.Add(Expression(text, slots[0]));
        result.Add(Optional(modifier, extra, value => value == extra ? text :
            Build(mode, value, pingpong && (mode == "fixed" || value.Length > 0))));
        result.Add(Choice("pingpong", pingpong ? "pingpong" : "once", ["once", "pingpong"],
            value => (value == "pingpong") == pingpong ? text : Build(mode, extra, value == "pingpong")));

        string Build(string target, string amount, bool reverse)
        {
            var duration = target == mode ? slots[0].Text : target == "fixed" ? "300ms" : "1";
            var line = $"segment {name} {target} {duration}";
            if (target == "fixed" && amount.Length > 0)
            {
                line += " repeat " + amount;
            }
            if (target == "flex" && (amount.Length > 0 || reverse))
            {
                line += " cycle " + (amount.Length > 0 ? amount : "300ms");
            }
            return reverse ? line + " pingpong" : line;
        }
    }

    private static void Keyframe(List<BlockField> result, string text, ImmutableArray<EffectScriptFormulaSlot> slots, FormulaKeyframe frame)
    {
        var properties = EffectScriptPropertyMetadata.PropertyNames;
        if (!properties.Contains(frame.Property))
        {
            properties = properties.Add(frame.Property);
        }
        result.Add(Expression(text, slots[0]));
        result.Add(Choice("property", frame.Property, [.. properties],
            property => property == frame.Property ? text : frame.SelectProperty(property).Text, FormulaKeyframe.PropertyName));
        result.Add(Choice("mode", frame.Mode, frame.Modes,
            mode => mode == frame.Mode ? text : frame.SelectMode(mode).Text));
        var values = slots.Where(s => s.Role == "value").ToArray();
        if (values.Length == 1)
        {
            values = Components(values[0]);
        }
        var axes = values.Length switch { 2 => "xy", 3 => "xyz", 4 => "rgba", _ => "" };
        for (var index = 0; index < values.Length; index++)
        {
            if (axes.Length > 0)
            {
                var axis = axes[index].ToString();
                var title = axis.ToUpperInvariant();
                result.Add(Expression(text, values[index], axis, FieldLabel("value") + " " + title) with
                {
                    Component = title
                });
            }
            else
            {
                result.Add(Expression(text, values[index], values.Length == 1 ? "value" : "value" + index));
            }
        }
        result.Add(Choice("curve", frame.Interpolation, ["linear", "hold", "ease-in", "ease-out", "ease-in-out", "power"],
            curve => curve == frame.Interpolation ? text : (frame with { Curve = curve == "power" ? "power(2)" : curve }).Text));
        if (slots[^1].Role == "exponent")
        {
            result.Add(Expression(text, slots[^1]));
        }
    }

    internal static EffectScriptFormulaSlot[] Components(EffectScriptFormulaSlot slot)
    {
        var value = slot.Text;
        var open = value.IndexOf('(');
        if (open < 0 || !value.EndsWith(')') || value[..open].Trim() is not ("" or "vec2" or "vec3" or "rgba"))
        {
            return [slot];
        }
        // Only split an outer constructor. A whole vector calculation remains a single expression.
        var depth = 0;
        var start = open + 1;
        var parts = new List<EffectScriptFormulaSlot>();
        foreach (var token in EffectScriptLanguage.Tokenize(value))
        {
            if (token.Length != 1)
            {
                continue;
            }
            var ch = value[token.Start];
            if (ch == '(')
            {
                depth++;
            }
            if (depth == 1 && ch is ',' or ')')
            {
                var source = value.AsSpan(start, token.Start - start);
                var part = source.Trim();
                if (part.IsEmpty)
                {
                    return [slot];
                }
                parts.Add(new("value", slot.Start + start + source.Length - source.TrimStart().Length, part.ToString()));
                start = token.Start + 1;
            }
            if (ch == ')' && --depth == 0 && token.Start != value.Length - 1)
            {
                return [slot];
            }
        }
        return depth == 0 && parts.Count is >= 2 and <= 4 ? [.. parts] : [slot];
    }

    private static void Variable(List<BlockField> result, string text, ImmutableArray<EffectScriptFormulaSlot> slots)
    {
        if (!slots.Any(s => s.Role is "option" or "suggest"))
        {
            var type = "";
            try
            {
                type = EffectScriptParameterValue.Parse(slots[0].Text).Kind.ToString().ToLowerInvariant();
            }
            catch (EffectScriptException)
            {
                // A type selection can repair a malformed constant.
            }
            result.Add(Choice("type", type, [.. defaults.Keys], value =>
                value == type || !defaults.TryGetValue(value, out var literal) ? text : slots[0].Replace(text, literal)));
        }
        var choice = 0;
        var previousEnd = 0;
        foreach (var slot in slots)
        {
            if (slot.Role is "option" or "suggest")
            {
                var ordinal = (++choice).ToString(CultureInfo.InvariantCulture);
                var label = ChoiceName(text[previousEnd..slot.Start]) ?? FieldLabel(slot.Role) + " " + ordinal;
                result.Add(Expression(text, slot, slot.Role + ordinal, label));
            }
            else
            {
                result.Add(Expression(text, slot));
            }
            previousEnd = slot.Start + slot.Length;
        }
        if (!slots.Any(s => s.Role == "label"))
        {
            result.Add(Optional("label", "", label => label.Length == 0 ? text :
                text + " label " + EffectScriptParameterValue.FromString(label).ToSource()));
        }
    }

    private static string? ChoiceName(string prefix)
    {
        var token = EffectScriptLanguage.Tokenize(prefix).LastOrDefault(t => t.Kind == EffectScriptSyntaxKind.STRING);
        if (token.Length == 0)
        {
            return null;
        }
        try
        {
            var name = EffectScriptParameterValue.Parse(prefix.Substring(token.Start, token.Length)).Text;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (EffectScriptException)
        {
            return null;
        }
    }

    private static BlockField Choice(string key, string value, string[] options, Func<string, string> replace, Func<string, string>? display = null) =>
        new(key, FieldLabel(key), value, options, display ?? ChoiceLabel, replace);

    private static BlockField Input(string key, string value, Func<string, string> replace) =>
        new(key, FieldLabel(key), value, [], static s => s, replace);

    private static BlockField Optional(string key, string value, Func<string, string> replace)
    {
        var label = FieldLabel(key);
        return new(key, label, value, [], static raw => raw.Length == 0 ? "+" : raw,
            raw => replace(raw.Trim()));
    }

    private static BlockField Expression(string text, EffectScriptFormulaSlot slot, string? key = null, string? label = null) =>
        new(key ?? slot.Role, label ?? FieldLabel(slot.Role), slot.Text, [], static raw => raw, raw => slot.Replace(text, raw));

    internal static Group Identifier(EffectDesignNode node) => identifier.Match(node.Text).Groups["id"];

    internal static string FieldLabel(string key) => key switch
    {
        "delay" or "stagger" or "order" or "state" or "unit" => BlockPalette.Label(key),
        "policy" => BlockPalette.Label("short-clip"),
        "curve" => Localization.Get("Workbench.Interpolation"),
        "pingpong" => Localization.Get("EffectDesigner.Field.direction"),
        _ => Localization.Get("EffectDesigner.Field." + key)
    };

    internal static string ChoiceLabel(string key) => key switch
    {
        "linear" => Localization.Get("Workbench.Linear"),
        "hold" => Localization.Get("Workbench.Hold"),
        "ease-in" => Localization.Get("Workbench.EaseIn"),
        "ease-out" => Localization.Get("Workbench.EaseOut"),
        "normal" => Localization.Get("Workbench.VisualState.Normal"),
        "active" => Localization.Get("Workbench.VisualState.Active"),
        "inactive" => Localization.Get("Workbench.VisualState.Inactive"),
        "formula" => Localization.Get("EffectDesigner.Formula"),
        "" => "…",
        _ => Localization.Get("EffectDesigner.Choice." + key)
    };
}
