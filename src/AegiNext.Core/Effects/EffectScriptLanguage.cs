using System.Text.RegularExpressions;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

/// <summary>Provides syntax highlighting and contextual completions for effect-script editors.</summary>
public static class EffectScriptLanguage
{
    private static readonly Regex tokens = new("#[^\\r\\n]*|\"(?:\\\\[^\\r\\n]|[^\"\\\\\\r\\n])*\"?|mask-node\\(\\s*\\d+\\s*,\\s*\\d+\\s*\\)\\.(?:position|in-handle|out-handle)|[+-]?(?:\\d+(?:\\.\\d+)?|\\.\\d+)(?:ms|s)?|(?:clip|effect|group)\\.[A-Za-z_][A-Za-z0-9_]*|[A-Za-z_][A-Za-z0-9_-]*|\\s+|.",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex karaokeParameter = new(@"(?m)^\s*var\s+karaoke\s*=", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex keyPrefix = new(@"^\s*at\s+(?:\([^)]*\)|\S+)\s+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex selectorWhitespace = new(@"mask-node\(\s*(\d+)\s*,\s*(\d+)\s*\)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly HashSet<string> keywords =
    [
        "effect", "version", "short-clip", "compress", "reject", "scope", "current", "subtitle", "unit", "group", "grapheme", "word", "line", "paragraph",
        "delay", "stagger", "order", "forward", "reverse", "state", "normal", "active", "inactive", "segment", "fixed", "flex", "repeat", "pingpong", "cycle", "at", "end",
        "var", "label", "options", "suggest", "if", "elif", "else", "for", "in", "and", "or", "not", "true", "false"
    ];
    private static readonly HashSet<string> scopeFields = ["unit", "delay", "stagger", "order", "state"];
    private static readonly string[] units = ["group", "grapheme", "chunk(2)", "word", "line", "paragraph", "split(\"、\", \",\")"];
    private static readonly string[] timingProperties = ["group.start", "group.end", "group.duration"];
    private static readonly string[] interpolation = ["linear", "hold", "ease-in", "ease-out", "ease-in-out", "power(2)"];

    /// <summary>Returns one directive without indentation or a trailing comment, preserving quoted delimiters.</summary>
    public static string GetDirective(string line, int lineNumber)
    {
        ArgumentNullException.ThrowIfNull(line);
        return EffectScriptV2Lexer.StripComment(line, lineNumber).Trim();
    }

    /// <summary>Classifies the source by UTF-16 range, including incomplete drafts.</summary>
    public static IReadOnlyList<EffectScriptSyntaxToken> Tokenize(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var hasKaraokeParameter = karaokeParameter.IsMatch(source);
        var result = new List<EffectScriptSyntaxToken>();
        foreach (Match match in tokens.Matches(source))
        {
            var value = match.Value;
            var kind = value[0] switch
            {
                '#' => EffectScriptSyntaxKind.COMMENT,
                '"' => EffectScriptSyntaxKind.STRING,
                _ when keywords.Contains(value) || value == "karaoke" && !hasKaraokeParameter => EffectScriptSyntaxKind.KEYWORD,
                _ when value is "clip.duration" or "clip.hasKaraoke" or "effect.duration" or "group.index" or "group.count" or "group.text" ||
                    timingProperties.Contains(value, StringComparer.Ordinal) => EffectScriptSyntaxKind.PROPERTY,
                _ when EffectScriptPropertyMetadata.TryGetProperty(value, out _) || value == "mask-node" => EffectScriptSyntaxKind.PROPERTY,
                _ when value is "base" or "offset" or "factor" or "rgba" or "vec2" or "vec3" or "range" or "chunk" or "split" => EffectScriptSyntaxKind.FUNCTION,
                _ when interpolation.Contains(value, StringComparer.Ordinal) || value == "power" => EffectScriptSyntaxKind.INTERPOLATION,
                _ when char.IsDigit(value[0]) || value[0] is '+' or '-' or '.' && value.Length > 1 => EffectScriptSyntaxKind.NUMBER,
                _ => EffectScriptSyntaxKind.TEXT
            };
            result.Add(new(match.Index, match.Length, kind));
        }

        return result;
    }

    /// <summary>Returns candidates and replacement ranges at a UTF-16 caret offset.</summary>
    public static IReadOnlyList<EffectScriptCompletionCandidate> Complete(string source, int caret)
    {
        ArgumentNullException.ThrowIfNull(source);
        caret = Math.Clamp(caret, 0, source.Length);
        var lineStart = source.LastIndexOf('\n', Math.Max(0, caret - 1), Math.Min(caret, source.Length));
        lineStart++;
        var prefix = source[lineStart..caret];
        if (StripComment(prefix, out var inString).Length != prefix.Length || inString)
        {
            return [];
        }
        var context = ReadContext(source[..lineStart]);

        var keyStart = keyPrefix.Match(prefix);
        if (keyStart.Success)
        {
            var propertyStart = keyStart.Length;
            var depth = 0;
            var end = propertyStart;
            for (; end < prefix.Length; end++)
            {
                var character = prefix[end];
                if (character == '(')
                {
                    depth++;
                }
                else if (character == ')')
                {
                    depth--;
                }
                else if (char.IsWhiteSpace(character) && depth == 0)
                {
                    break;
                }
            }

            if (end == prefix.Length)
            {
                var partialProperty = prefix[propertyStart..];
                var propertyCandidates = PropertyCandidates(context);
                var closing = partialProperty.IndexOf(')', StringComparison.Ordinal);
                if (partialProperty.StartsWith("mask-node(", StringComparison.Ordinal) && closing >= 0)
                {
                    var stem = partialProperty[..(closing + 1)] + ".";
                    propertyCandidates = context.TextRange || context.State != SubtitleAnimationState.NORMAL ? [] :
                        [stem + "position", stem + "in-handle", stem + "out-handle"];
                }

                return propertyCandidates.Where(name => name.StartsWith(partialProperty, StringComparison.Ordinal))
                    .Select(name => new EffectScriptCompletionCandidate(lineStart + propertyStart, partialProperty.Length, name, name,
                        ValueHint(name))).ToArray();
            }
        }

        var replacementStart = caret;
        while (replacementStart > lineStart && (char.IsLetterOrDigit(source[replacementStart - 1]) || source[replacementStart - 1] is '-' or '_' or '.'))
        {
            replacementStart--;
        }

        var partial = source[replacementStart..caret];
        var before = source[lineStart..replacementStart].Trim();
        var words = selectorWhitespace.Replace(before, "mask-node($1,$2)")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var candidates = new List<(string Text, EffectScriptCompletionHint Hint)>();
        if (words.Length == 0)
        {
            if (!context.HasHeader)
            {
                candidates.Add(("effect \"my-effect\" version 3", EffectScriptCompletionHint.HEADER));
            }
            else
            {
                if (context.Block == "segment")
                {
                    candidates.Add(("at 0 ", EffectScriptCompletionHint.AT));
                    candidates.Add(("at 1 ", EffectScriptCompletionHint.ENDPOINTS));
                    candidates.Add(("end", EffectScriptCompletionHint.END));
                }
                else if (!context.HasShortClip)
                {
                    candidates.Add(("short-clip compress", EffectScriptCompletionHint.COMPRESS));
                    candidates.Add(("short-clip reject", EffectScriptCompletionHint.REJECT));
                }
                else if (context.VersionTwo && context.Block is null)
                {
                    candidates.Add(("scope letters current", EffectScriptCompletionHint.SCOPE));
                    candidates.Add(("scope whole subtitle", EffectScriptCompletionHint.SCOPE));
                    candidates.Add(("scope part range(1,1)", EffectScriptCompletionHint.SCOPE));
                }
                else
                {
                    if (context.VersionTwo && !context.ScopeBodyStarted)
                    {
                        AddScopeFields(candidates, context);
                    }
                    candidates.Add(("segment enter fixed 300ms", EffectScriptCompletionHint.FIXED));
                    candidates.Add(("segment stay flex 1", EffectScriptCompletionHint.FLEX));
                    if (context.VersionTwo)
                    {
                        candidates.Add(("end", EffectScriptCompletionHint.SCOPE_END));
                    }
                }
            }
        }

        else if (words[0] == "short-clip")
        {
            candidates.Add(("compress", EffectScriptCompletionHint.COMPRESS));
            candidates.Add(("reject", EffectScriptCompletionHint.REJECT));
        }
        else if (context.VersionTwo && words[0] == "scope" && words.Length == 2 && context.Block is null)
        {
            candidates.Add(("current", EffectScriptCompletionHint.TARGET));
            candidates.Add(("subtitle", EffectScriptCompletionHint.TARGET));
            candidates.Add(("range(1,1)", EffectScriptCompletionHint.TARGET));
        }
        else if (context.VersionTwo && context.Block == "scope" && !context.ScopeBodyStarted && words.Length == 1 &&
                 !context.ScopeFields.Contains(words[0]))
        {
            AddScopeFieldValues(candidates, words[0], context);
        }
        else if (words[0] == "segment" && words.Length == 2 && (!context.VersionTwo || context.Block == "scope"))
        {
            candidates.Add(("fixed 300ms", EffectScriptCompletionHint.FIXED));
            candidates.Add(("flex 1", EffectScriptCompletionHint.FLEX));
        }
        else if (context.VersionTwo && words[0] == "segment" && words.Length >= 4 && context.Block == "scope")
        {
            AddSegmentModifiers(candidates, words);
        }
        else if (words[0] == "at" && words.Length == 2)
        {
            candidates.AddRange(PropertyCandidates(context).Select(value => (value, ValueHint(value))));
        }
        else if (words[0] == "at" && words.Length == 3)
        {
            var vector = EffectScriptPropertyMetadata.TryGetProperty(words[2], out var property) &&
                AnimationPropertyMetadata.GetValueKind(EffectScriptPropertyMetadata.GetAnimationProperty(property)) == AnimationValueKind.VECTOR;
            if (EffectScriptPropertyMetadata.TryGetProperty(words[2], out var colorProperty) &&
                AnimationPropertyMetadata.GetValueKind(EffectScriptPropertyMetadata.GetAnimationProperty(colorProperty)) == AnimationValueKind.COLOR)
            {
                candidates.Add(("base", EffectScriptCompletionHint.BASE));
                candidates.Add(("rgba(1, 1, 1, 1)", EffectScriptCompletionHint.COLOR));
            }
            else if (words[2] == "path-progress")
            {
                candidates.Add(("0", EffectScriptCompletionHint.PATH));
                candidates.Add(("1", EffectScriptCompletionHint.PATH));
            }
            else
            {
                candidates.Add(("base", EffectScriptCompletionHint.BASE));
                candidates.Add((vector ? "offset(0, 0)" : "offset(0)", EffectScriptCompletionHint.OFFSET));
                candidates.Add((vector ? "factor(1, 1)" : "factor(1)", EffectScriptCompletionHint.FACTOR));
                candidates.Add((vector ? "(0, 0)" : "0", EffectScriptCompletionHint.ABSOLUTE));
            }
        }
        else if (words[0] == "at" && words.Length >= 4 && (!before.Contains('(', StringComparison.Ordinal) || before.Contains(')', StringComparison.Ordinal)))
        {
            candidates.AddRange(interpolation.Select(value => (value, EffectScriptCompletionHint.INTERPOLATION)));
        }

        if (context.VersionThree && words.Length == 0)
        {
            candidates.Add(("if true", EffectScriptCompletionHint.IF));
            candidates.Add(("elif false", EffectScriptCompletionHint.IF));
            candidates.Add(("else", EffectScriptCompletionHint.IF));
            candidates.Add(("for i in range(0, 3)", EffectScriptCompletionHint.FOR));
            if (context.Block is null)
            {
                candidates.Add(("var duration = 0.1s", EffectScriptCompletionHint.PARAMETER));
            }
        }
        if (context.VersionThree && words.FirstOrDefault() == "var")
        {
            candidates.Add(("label \"Name\"", EffectScriptCompletionHint.PARAMETER));
            candidates.Add(("options [\"Fast\": 50ms, \"Slow\": 200ms]", EffectScriptCompletionHint.OPTIONS));
            candidates.Add(("suggest [\"Fast\": 50ms, \"Slow\": 200ms]", EffectScriptCompletionHint.SUGGEST));
        }
        if (context.VersionThree && words.FirstOrDefault() is "at" or "if" or "elif" or "for" or "delay" or "stagger" or "segment" &&
            !(context.KaraokeGrouping && words[0] == "stagger"))
        {
            candidates.AddRange(Regex.Matches(source[..lineStart], @"(?m)^\s*var\s+([A-Za-z_][A-Za-z0-9_]*)")
                .Select(match => (match.Groups[1].Value, EffectScriptCompletionHint.PARAMETER)));
            candidates.Add(("clip.duration", EffectScriptCompletionHint.CONTEXT));
            candidates.Add(("effect.duration", EffectScriptCompletionHint.CONTEXT));
            var conditional = words[0] is "if" or "elif";
            if (conditional)
            {
                candidates.Add(("clip.hasKaraoke", EffectScriptCompletionHint.CONTEXT));
            }
            if (context.Block is not null && (conditional || words[0] == "at" && context.Block == "segment" ||
                words[0] == "segment" && words.Length >= 3 || words[0] == "for" && before.Contains("range(", StringComparison.Ordinal)))
            {
                candidates.Add(("group.index", EffectScriptCompletionHint.CONTEXT));
                candidates.Add(("group.count", EffectScriptCompletionHint.CONTEXT));
                if (conditional)
                {
                    candidates.Add(("group.text", EffectScriptCompletionHint.CONTEXT));
                }
                if (context.KaraokeGrouping)
                {
                    candidates.AddRange(timingProperties.Select(name => (name, EffectScriptCompletionHint.CONTEXT)));
                }
            }
        }

        return candidates.Where(item => item.Text.StartsWith(partial, StringComparison.Ordinal))
            .Select(item => new EffectScriptCompletionCandidate(replacementStart, caret - replacementStart, item.Text, item.Text, item.Hint)).ToArray();
    }

    private static string StripComment(string line, out bool inString)
    {
        inString = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (inString && character == '\\')
            {
                index++;
            }
            else if (character == '"')
            {
                inString = !inString;
            }
            else if (!inString && character == '#')
            {
                return line[..index];
            }
        }
        return line;
    }

    private static EffectScriptLanguageContext ReadContext(string source)
    {
        var blocks = new List<string>();
        var fields = new HashSet<string>();
        var versionTwo = false;
        var versionThree = false;
        var hasHeader = false;
        var hasShortClip = false;
        var scopeBodyStarted = false;
        var karaokeGrouping = false;
        var hasKaraokeParameter = karaokeParameter.IsMatch(source);
        var explicitRange = false;
        var textRange = false;
        var state = SubtitleAnimationState.NORMAL;
        foreach (var raw in source.Split('\n'))
        {
            var line = StripComment(raw, out _).Trim().TrimStart('\uFEFF');
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                continue;
            }
            if (words[0] == "effect")
            {
                hasHeader = true;
                versionTwo = words.Length >= 3 && words[^2] == "version" && words[^1] is "2" or "3";
                versionThree = words.Length >= 3 && words[^2] == "version" && words[^1] == "3";
            }
            else if (words[0] == "short-clip")
            {
                hasShortClip = true;
            }
            else if (words[0] is "if" or "for")
            {
                scopeBodyStarted |= blocks.Contains("scope");
                blocks.Add(words[0]);
            }
            else if (versionTwo && words[0] == "scope" && !blocks.Contains("scope") && !blocks.Contains("segment"))
            {
                blocks.Add("scope");
                fields.Clear();
                scopeBodyStarted = false;
                karaokeGrouping = false;
                explicitRange = words.Length >= 3 && words[2].StartsWith("range(", StringComparison.Ordinal);
                textRange = explicitRange;
                state = SubtitleAnimationState.NORMAL;
            }
            else if (words[0] == "segment" && (blocks.Count == 0 && !versionTwo || blocks.Contains("scope") && !blocks.Contains("segment")))
            {
                blocks.Add("segment");
                scopeBodyStarted = true;
            }
            else if (words[0] == "end" && words.Length == 1 && blocks.Count > 0)
            {
                var closing = blocks[^1];
                blocks.RemoveAt(blocks.Count - 1);
                if (closing == "scope")
                {
                    fields.Clear();
                    scopeBodyStarted = false;
                    karaokeGrouping = false;
                    textRange = false;
                    state = SubtitleAnimationState.NORMAL;
                }
            }
            else if (!scopeBodyStarted && blocks.Contains("scope") && scopeFields.Contains(words[0]))
            {
                fields.Add(words[0]);
                if (words.Length >= 2 && words[0] == "unit")
                {
                    textRange = explicitRange || words[1] != "group";
                    karaokeGrouping = versionThree && words.Length == 2 &&
                        (words[1] == "\"karaoke\"" || words[1] == "karaoke" && !hasKaraokeParameter);
                }
                else if (words.Length >= 2 && words[0] == "state")
                {
                    state = words[1] switch
                    {
                        "active" => SubtitleAnimationState.ACTIVE,
                        "inactive" => SubtitleAnimationState.INACTIVE,
                        _ => SubtitleAnimationState.NORMAL
                    };
                }
            }
        }
        return new(versionTwo, hasHeader, hasShortClip, blocks.LastOrDefault(block => block is "scope" or "segment"),
            fields, scopeBodyStarted, textRange, state, versionThree, karaokeGrouping, hasKaraokeParameter);
    }

    private static IEnumerable<string> PropertyCandidates(EffectScriptLanguageContext context)
    {
        return EffectScriptPropertyMetadata.PropertyNames.Where(name =>
        {
            EffectScriptPropertyMetadata.TryGetProperty(name, out var property);
            var animationProperty = EffectScriptPropertyMetadata.GetAnimationProperty(property);
            return (!context.TextRange || AnimationPropertyMetadata.IsTextRangeProperty(animationProperty)) &&
                   (context.State == SubtitleAnimationState.NORMAL || AnimationPropertyMetadata.IsSubtitleVisualProperty(animationProperty));
        });
    }

    private static void AddScopeFields(List<(string Text, EffectScriptCompletionHint Hint)> candidates, EffectScriptLanguageContext context)
    {
        if (!context.ScopeFields.Contains("unit"))
        {
            candidates.Add(("unit grapheme", EffectScriptCompletionHint.UNIT));
            candidates.Add(("unit group", EffectScriptCompletionHint.UNIT));
            if (context.VersionThree)
            {
                candidates.Add(("unit " + context.KaraokeUnit, EffectScriptCompletionHint.UNIT));
            }
        }
        if (!context.ScopeFields.Contains("delay"))
        {
            candidates.Add(("delay 0ms", EffectScriptCompletionHint.DELAY));
        }
        if (!context.ScopeFields.Contains("stagger") && !context.KaraokeGrouping)
        {
            candidates.Add(("stagger 60ms", EffectScriptCompletionHint.STAGGER));
        }
        if (!context.ScopeFields.Contains("order"))
        {
            candidates.Add(("order forward", EffectScriptCompletionHint.ORDER));
        }
        if (!context.ScopeFields.Contains("state"))
        {
            candidates.Add(("state normal", EffectScriptCompletionHint.STATE));
        }
    }

    private static void AddScopeFieldValues(List<(string Text, EffectScriptCompletionHint Hint)> candidates, string field, EffectScriptLanguageContext context)
    {
        switch (field)
        {
            case "unit":
                candidates.AddRange(units.Select(value => (value, EffectScriptCompletionHint.UNIT)));
                if (context.VersionThree)
                {
                    candidates.Add((context.KaraokeUnit, EffectScriptCompletionHint.UNIT));
                }
                break;
            case "delay":
                candidates.Add(("0ms", EffectScriptCompletionHint.DELAY));
                candidates.Add(("100ms", EffectScriptCompletionHint.DELAY));
                break;
            case "stagger":
                if (context.KaraokeGrouping)
                {
                    candidates.Add(("0ms", EffectScriptCompletionHint.STAGGER));
                    break;
                }
                candidates.Add(("60ms", EffectScriptCompletionHint.STAGGER));
                candidates.Add(("300ms", EffectScriptCompletionHint.STAGGER));
                break;
            case "order":
                candidates.Add(("forward", EffectScriptCompletionHint.ORDER));
                candidates.Add(("reverse", EffectScriptCompletionHint.ORDER));
                break;
            case "state":
                candidates.Add(("normal", EffectScriptCompletionHint.STATE));
                candidates.Add(("active", EffectScriptCompletionHint.STATE));
                candidates.Add(("inactive", EffectScriptCompletionHint.STATE));
                break;
        }
    }

    private static void AddSegmentModifiers(List<(string Text, EffectScriptCompletionHint Hint)> candidates, string[] words)
    {
        if (words[^1] == "repeat" && words[2] == "fixed")
        {
            candidates.Add(("1", EffectScriptCompletionHint.REPEAT));
        }
        else if (words[^1] == "cycle" && words[2] == "flex")
        {
            candidates.Add(("300ms", EffectScriptCompletionHint.CYCLE));
        }
        else if (words[2] == "fixed")
        {
            if (!words.Contains("repeat", StringComparer.Ordinal))
            {
                candidates.Add(("repeat 1", EffectScriptCompletionHint.REPEAT));
            }
            if (!words.Contains("pingpong", StringComparer.Ordinal))
            {
                candidates.Add(("pingpong", EffectScriptCompletionHint.PING_PONG));
            }
        }
        else if (words[2] == "flex")
        {
            if (!words.Contains("cycle", StringComparer.Ordinal))
            {
                candidates.Add(("cycle 300ms", EffectScriptCompletionHint.CYCLE));
            }
            else if (!words.Contains("pingpong", StringComparer.Ordinal))
            {
                candidates.Add(("pingpong", EffectScriptCompletionHint.PING_PONG));
            }
        }
    }

    private static EffectScriptCompletionHint ValueHint(string propertyName)
    {
        var kind = EffectScriptPropertyMetadata.TryGetProperty(propertyName, out var property)
            ? AnimationPropertyMetadata.GetValueKind(EffectScriptPropertyMetadata.GetAnimationProperty(property)) : AnimationValueKind.SCALAR;
        return kind switch
        {
            AnimationValueKind.VECTOR => EffectScriptCompletionHint.VECTOR,
            AnimationValueKind.COLOR => EffectScriptCompletionHint.COLOR,
            _ => EffectScriptCompletionHint.SCALAR
        };
    }
}
