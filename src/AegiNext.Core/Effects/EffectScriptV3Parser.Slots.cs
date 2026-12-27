using System.Collections.Immutable;

namespace AegiNext.Core.Effects;

internal sealed partial class EffectScriptV3Parser
{
    internal static ImmutableArray<EffectScriptFormulaSlot> GetSlots(string line)
    {
        string text;
        try
        {
            text = EffectScriptLanguage.GetDirective(line, 1);
        }
        catch (EffectScriptException)
        {
            // An unfinished quote has no reliable end. Keep the editable raw line until it is closed.
            return [];
        }
        var space = text.IndexOf(' ');
        if (space <= 0)
        {
            return [];
        }

        var offset = line.Length - line.TrimStart().Length;
        var kind = text[..space];
        var result = ImmutableArray.CreateBuilder<EffectScriptFormulaSlot>();
        switch (kind)
        {
            case "if":
            case "elif":
                Add("condition", space + 1, text.Length);
                break;
            case "delay":
            case "stagger":
            case "order":
            case "state":
            case "unit":
                var field = text[(space + 1)..].Trim();
                if (kind == "unit" && (field.StartsWith("split(", StringComparison.Ordinal) || field.StartsWith("chunk(", StringComparison.Ordinal)))
                {
                    Arguments(kind, text.IndexOf('('), text.Length);
                }
                else if (!(kind == "unit" && field is "grapheme" or "group" or "word" or "line" or "paragraph" ||
                    kind == "order" && field is "forward" or "reverse" || kind == "state" && field is "normal" or "active" or "inactive"))
                {
                    Add(kind, space + 1, text.Length);
                }
                break;
            case "for":
                if (loop.Match(text) is { Success: true } iteration)
                {
                    Arguments("for", iteration.Groups["range"].Index + "range".Length, text.Length);
                }
                break;
            case "var":
                var body = text[(space + 1)..].TrimStart();
                if (variable.Match(body) is { Success: true } declaration)
                {
                    Modifiers("default", text.Length - body.Length + declaration.Groups["rest"].Index, ["label", "options", "suggest"]);
                }
                break;
            case "scope":
            case "segment":
                if (namedBlock.Match(text) is { Success: true } block)
                {
                    var rest = block.Groups["rest"];
                    if (kind == "segment" && rest.Value.IndexOf(' ') is var split && split > 0)
                    {
                        Modifiers(rest.Value[..split] == "fixed" ? "duration" : "weight", rest.Index + split + 1, ["repeat", "cycle", "pingpong"]);
                    }
                    else if (kind == "scope" && rest.Value is not ("current" or "subtitle"))
                    {
                        if (rest.Value.StartsWith("range(", StringComparison.Ordinal))
                        {
                            Arguments("range", rest.Index + "range".Length, text.Length);
                        }
                        else
                        {
                            Add("target", rest.Index, text.Length);
                        }
                    }
                }
                break;
            case "at":
                if (keyframe.Match(text) is { Success: true } key)
                {
                    var progress = key.Groups["progress"];
                    Add("progress", progress.Index, progress.Index + progress.Length);
                    var value = key.Groups["value"];
                    var interpolation = MatchInterpolation(value.Value);
                    var end = interpolation.Success ? value.Index + interpolation.Index : text.Length;
                    var content = text[value.Index..end];
                    if (content.StartsWith("offset(", StringComparison.Ordinal) || content.StartsWith("factor(", StringComparison.Ordinal))
                    {
                        Arguments("value", value.Index + "offset".Length, end);
                    }
                    else if (content != "base")
                    {
                        Add("value", value.Index, end);
                    }
                    if (interpolation.Groups["curve"].Value.StartsWith("power(", StringComparison.Ordinal))
                    {
                        Add("exponent", value.Index + interpolation.Groups["curve"].Index + "power(".Length, text.Length - 1);
                    }
                }
                break;
        }
        return result.ToImmutable();

        void Add(string role, int start, int end)
        {
            while (start < end && char.IsWhiteSpace(text[start]))
            {
                start++;
            }
            if (start < end)
            {
                result.Add(new(role, offset + start, text[start..end].TrimEnd()));
            }
        }

        void Arguments(string role, int open, int end)
        {
            if (end <= open + 1 || text[end - 1] != ')')
            {
                return;
            }
            var index = 0;
            foreach (var (part, start) in Parts(text, open + 1, end - 1, ','))
            {
                var name = role switch
                {
                    "for" => index switch { 0 => "start", 1 => "stop", _ => "step" },
                    "range" => index == 0 ? "start" : "count",
                    _ => role
                };
                Add(name, start, start + part.Length);
                index++;
            }
        }

        void Modifiers(string role, int start, string[] names)
        {
            foreach (var (part, position) in Parts(text, start, text.Length, ' '))
            {
                if (names.Contains(part, StringComparer.Ordinal))
                {
                    Emit(role, start, position);
                    role = part;
                    start = position + part.Length;
                }
            }
            Emit(role, start, text.Length);
        }

        void Emit(string role, int start, int end)
        {
            if (role == "pingpong")
            {
                return;
            }
            if (role is not ("options" or "suggest"))
            {
                Add(role, start, end);
                return;
            }
            var begin = text.IndexOf('[', start, end - start);
            var stop = text[..end].TrimEnd().Length - 1;
            if (begin < 0 || stop <= begin || text[stop] != ']')
            {
                return;
            }
            foreach (var (pair, position) in Parts(text, begin + 1, stop, ','))
            {
                var values = SplitTopLevel(pair, ':');
                if (values.Count == 2)
                {
                    Add(role == "options" ? "option" : role, position + pair.Length - values[1].Length, position + pair.Length);
                }
            }
        }
    }

    private static IEnumerable<(string Text, int Position)> Parts(string text, int start, int end, char separator)
    {
        foreach (var part in SplitTopLevel(text[start..end], separator))
        {
            if (part.Length > 0)
            {
                var position = text.IndexOf(part, start, StringComparison.Ordinal);
                yield return (part, position);
                start = position + part.Length;
            }
        }
    }
}
