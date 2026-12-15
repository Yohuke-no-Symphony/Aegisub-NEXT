using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Effects;

internal sealed class EffectScriptV2Parser
{
    private static readonly Regex headerPattern = Pattern(@"^effect\s+""(?<id>[a-z][a-z0-9.-]{0,63})""\s+version\s+2$");
    private static readonly Regex scopePattern = Pattern(@"^scope\s+(?<name>[a-z][a-z0-9.-]{0,63})\s+(?<target>current|subtitle|range\(\s*\d+\s*,\s*\d+\s*\))$");
    private static readonly Regex rangePattern = Pattern(@"^range\(\s*(?<start>\d+)\s*,\s*(?<count>\d+)\s*\)$");
    private static readonly Regex segmentPattern = Pattern(@"^segment\s+(?<name>[a-z][a-z0-9.-]{0,63})\s+(?<kind>fixed|flex)\s+(?<amount>\S+)(?:\s+(?<modifiers>.*))?$");
    private static readonly Regex fieldPattern = Pattern(@"^(?<field>[a-z][a-z-]*)\s+(?<value>.+)$");
    private static readonly Regex chunkPattern = Pattern(@"^chunk\(\s*(?<count>\d+)\s*\)$");
    private readonly ImmutableArray<EffectScriptScope>.Builder scopes = ImmutableArray.CreateBuilder<EffectScriptScope>();
    private readonly ImmutableArray<EffectScriptSegment>.Builder segments = ImmutableArray.CreateBuilder<EffectScriptSegment>();
    private readonly ImmutableArray<EffectScriptKeyframe>.Builder keys = ImmutableArray.CreateBuilder<EffectScriptKeyframe>();
    private readonly HashSet<string> scopeNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> fields = new(StringComparer.Ordinal);
    private string? id;
    private EffectScriptShortClipPolicy? policy;
    private string? scopeName;
    private EffectScriptTargetSelector? target;
    private EffectScriptUnit unit = new(EffectScriptUnitKind.GROUP);
    private MediaTime delay = MediaTime.Zero;
    private MediaTime stagger = MediaTime.Zero;
    private EffectScriptOrder order;
    private SubtitleAnimationState state;
    private int scopeLine;
    private int scopeColumn;
    private bool fieldsClosed;
    private string? segmentName;
    private MediaTime? fixedDuration;
    private decimal flexWeight;
    private int repeatCount = 1;
    private bool pingPong;
    private MediaTime? cycleDuration;
    private int segmentLine;
    private int segmentColumn;
    private int segmentCount;
    private int keyCount;

    internal static EffectScript Parse(string source)
    {
        return new EffectScriptV2Parser().ParseCore(source);
    }

    private EffectScript ParseCore(string source)
    {
        var lines = source.TrimStart('\uFEFF').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = index + 1;
            var text = EffectScriptV2Lexer.StripComment(lines[index], line).Trim();
            var column = lines[index].TakeWhile(char.IsWhiteSpace).Count() + 1;
            if (text.Length == 0)
            {
                continue;
            }
            if (id is null)
            {
                var header = headerPattern.Match(text);
                if (!header.Success)
                {
                    throw new EffectScriptException("The first directive must be effect \"id\" version 2, using a stable effect ID.", line, column);
                }
                id = header.Groups["id"].Value;
            }
            else if (policy is null)
            {
                policy = text switch
                {
                    "short-clip compress" => EffectScriptShortClipPolicy.COMPRESS,
                    "short-clip reject" => EffectScriptShortClipPolicy.REJECT,
                    _ => throw new EffectScriptException("It is necessary to explicitly specify either \"short-clip compress\" or \"short-clip reject\".", line, column)
                };
            }
            else if (scopeName is null)
            {
                StartScope(text, line, column);
            }
            else if (segmentName is not null)
            {
                if (text == "end")
                {
                    EndSegment();
                }
                else
                {
                    if (++keyCount > EffectScriptValidator.MAXIMUM_KEYFRAMES)
                    {
                        throw new EffectScriptException("The keyframe count exceeds the total script budget.", line, column);
                    }
                    keys.Add(EffectScriptParser.ParseKeyframe(text, line, column));
                }
            }
            else if (text == "end")
            {
                scopes.Add(new(scopeName, target!, segments.ToImmutable(), scopeLine, scopeColumn)
                {
                    Unit = unit,
                    Delay = delay,
                    Stagger = stagger,
                    Order = order,
                    State = state
                });
                segments.Clear();
                scopeName = null;
            }
            else if (text.StartsWith("segment", StringComparison.Ordinal) &&
                (text.Length == 7 || char.IsWhiteSpace(text[7])))
            {
                StartSegment(text, line, column);
            }
            else
            {
                ParseField(text, line, column);
            }
        }
        if (id is null || policy is null)
        {
            throw new EffectScriptException("Missing script identifier or short clip rules.");
        }
        if (segmentName is not null)
        {
            throw new EffectScriptException("The time period lacks a \"end\" marker.", segmentLine, segmentColumn);
        }
        if (scopeName is not null)
        {
            throw new EffectScriptException("The scope of action lacks a \"end\" parameter.", scopeLine, scopeColumn);
        }
        var result = new EffectScript(id, policy.Value, []) { Version = 2, Scopes = scopes.ToImmutable() };
        EffectScriptValidator.Validate(result);
        return result;
    }

    private void StartScope(string text, int line, int column)
    {
        var scope = scopePattern.Match(text);
        if (!scope.Success)
        {
            throw new EffectScriptException("Start with \"scope name current\", \"scope name subtitle\", or \"scope name range(start, count)\". The range start is one-based.", line, column);
        }
        if (scopes.Count >= EffectScriptValidator.MAXIMUM_SCOPES)
        {
            throw new EffectScriptException("The scope count exceeds the budget.", line, column);
        }
        scopeName = scope.Groups["name"].Value;
        if (!scopeNames.Add(scopeName))
        {
            throw new EffectScriptException("The name of the scope of action must be unique.", line, column + scope.Groups["name"].Index);
        }
        target = ParseTarget(scope.Groups["target"].Value, line, column + scope.Groups["target"].Index);
        unit = new(EffectScriptUnitKind.GROUP);
        delay = MediaTime.Zero;
        stagger = MediaTime.Zero;
        order = EffectScriptOrder.FORWARD;
        state = SubtitleAnimationState.NORMAL;
        fields.Clear();
        fieldsClosed = false;
        scopeLine = line;
        scopeColumn = column;
    }

    private void StartSegment(string text, int line, int column)
    {
        var segment = segmentPattern.Match(text);
        if (!segment.Success)
        {
            throw new EffectScriptException("Start with \"segment name fixed duration\" or \"segment name flex weight\".", line, column);
        }
        if (++segmentCount > EffectScriptValidator.MAXIMUM_SEGMENTS)
        {
            throw new EffectScriptException("The segment count exceeds the total script budget.", line, column);
        }
        fieldsClosed = true;
        segmentName = segment.Groups["name"].Value;
        var amount = segment.Groups["amount"].Value;
        var amountColumn = column + segment.Groups["amount"].Index;
        fixedDuration = segment.Groups["kind"].Value == "fixed" ? EffectScriptParser.ParseDuration(amount, line, amountColumn) : null;
        flexWeight = fixedDuration.HasValue ? 0 : EffectScriptParser.ParseDecimal(amount, line, amountColumn);
        repeatCount = 1;
        pingPong = false;
        cycleDuration = null;
        var modifiers = segment.Groups["modifiers"];
        ParseModifiers(modifiers.Value, line, column + modifiers.Index);
        if (!fixedDuration.HasValue && pingPong && !cycleDuration.HasValue)
        {
            throw new EffectScriptException("Using pingpong in a flex segment requires a cycle duration.", line, column);
        }
        segmentLine = line;
        segmentColumn = column;
    }

    private void ParseModifiers(string text, int line, int column)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var offset = 0;
        while (offset < text.Length)
        {
            EffectScriptV2Lexer.SkipWhitespace(text, ref offset);
            if (offset == text.Length)
            {
                break;
            }
            var start = offset;
            var token = ReadWord(text, ref offset);
            if (!seen.Add(token))
            {
                throw new EffectScriptException("A segment modifier may be specified only once.", line, column + start);
            }
            switch (token)
            {
                case "pingpong":
                    pingPong = true;
                    break;
                case "repeat":
                    if (!fixedDuration.HasValue)
                    {
                        throw new EffectScriptException("The \"repeat\" parameter is used only for fixed segments.", line, column + start);
                    }
                    EffectScriptV2Lexer.SkipWhitespace(text, ref offset);
                    var repeatStart = offset;
                    repeatCount = ParsePositiveInteger(ReadWord(text, ref offset), line, column + repeatStart);
                    break;
                case "cycle":
                    if (fixedDuration.HasValue)
                    {
                        throw new EffectScriptException("The \"cycle\" keyword is used only in the free section.", line, column + start);
                    }
                    EffectScriptV2Lexer.SkipWhitespace(text, ref offset);
                    var durationStart = offset;
                    cycleDuration = EffectScriptParser.ParseDuration(ReadWord(text, ref offset), line, column + durationStart);
                    break;
                default:
                    throw new EffectScriptException($"Unknown time period notation: {token}.", line, column + start);
            }
        }
    }

    private void EndSegment()
    {
        segments.Add(new(segmentName!, fixedDuration, flexWeight, keys.ToImmutable(), segmentLine, segmentColumn)
        {
            RepeatCount = repeatCount,
            PingPong = pingPong,
            CycleDuration = cycleDuration
        });
        keys.Clear();
        segmentName = null;
    }

    private void ParseField(string text, int line, int column)
    {
        if (fieldsClosed)
        {
            throw new EffectScriptException("Scope fields must appear before the first segment.", line, column);
        }
        var match = fieldPattern.Match(text);
        if (!match.Success)
        {
            throw new EffectScriptException("Expected a scope field or a segment declaration.", line, column);
        }
        var name = match.Groups["field"].Value;
        if (!fields.Add(name))
        {
            throw new EffectScriptException("Scope fields must be unique.", line, column);
        }
        var value = match.Groups["value"].Value;
        var valueColumn = column + match.Groups["value"].Index;
        switch (name)
        {
            case "unit":
                unit = ParseUnit(value, line, valueColumn);
                break;
            case "delay":
                delay = EffectScriptParser.ParseDuration(value, line, valueColumn, true);
                break;
            case "stagger":
                stagger = EffectScriptParser.ParseDuration(value, line, valueColumn, true);
                break;
            case "order":
                order = value switch
                {
                    "forward" => EffectScriptOrder.FORWARD,
                    "reverse" => EffectScriptOrder.REVERSE,
                    _ => throw new EffectScriptException("The value of \"order\" should be either \"forward\" or \"reverse\".", line, valueColumn)
                };
                break;
            case "state":
                state = value switch
                {
                    "normal" => SubtitleAnimationState.NORMAL,
                    "active" => SubtitleAnimationState.ACTIVE,
                    "inactive" => SubtitleAnimationState.INACTIVE,
                    _ => throw new EffectScriptException("The value of \"state\" should be \"normal\", \"active\", or \"inactive\".", line, valueColumn)
                };
                break;
            default:
                throw new EffectScriptException($"Unknown scope fields: {name}.", line, column);
        }
    }

    private static EffectScriptTargetSelector ParseTarget(string text, int line, int column)
    {
        if (text == "current")
        {
            return new(EffectScriptTargetKind.CURRENT);
        }
        if (text == "subtitle")
        {
            return new(EffectScriptTargetKind.SUBTITLE);
        }
        var match = rangePattern.Match(text);
        var start = ParsePositiveInteger(match.Groups["start"].Value, line, column + match.Groups["start"].Index);
        var count = ParsePositiveInteger(match.Groups["count"].Value, line, column + match.Groups["count"].Index);
        if ((long)start + count - 1 > int.MaxValue)
        {
            throw new EffectScriptException("The fixed grapheme range exceeds the integer representation range.", line, column);
        }
        return new(EffectScriptTargetKind.RANGE, start, count);
    }

    private static EffectScriptUnit ParseUnit(string text, int line, int column)
    {
        var kind = text switch
        {
            "group" => EffectScriptUnitKind.GROUP,
            "grapheme" => EffectScriptUnitKind.GRAPHEME,
            "word" => EffectScriptUnitKind.WORD,
            "line" => EffectScriptUnitKind.LINE,
            "paragraph" => EffectScriptUnitKind.PARAGRAPH,
            _ => (EffectScriptUnitKind?)null
        };
        if (kind.HasValue)
        {
            return new(kind.Value);
        }
        var chunk = chunkPattern.Match(text);
        if (chunk.Success)
        {
            return new(EffectScriptUnitKind.CHUNK)
            {
                Count = ParsePositiveInteger(chunk.Groups["count"].Value, line, column + chunk.Groups["count"].Index)
            };
        }
        if (text.StartsWith("split(", StringComparison.Ordinal) && text.EndsWith(')'))
        {
            return ParseSplit(text[6..^1], line, column + 6);
        }
        throw new EffectScriptException("The value of \"unit\" can be either \"group\", \"grapheme\", \"chunk\"(quantity), \"word\", \"line\", \"paragraph\", or \"split\"(string…).", line, column);
    }

    private static EffectScriptUnit ParseSplit(string text, int line, int column)
    {
        var delimiters = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var offset = 0;
        while (true)
        {
            EffectScriptV2Lexer.SkipWhitespace(text, ref offset);
            var start = offset;
            var delimiter = EffectScriptV2Lexer.ReadString(text, ref offset, line, column);
            if (!seen.Add(delimiter))
            {
                throw new EffectScriptException("The split delimiter must not be repeated.", line, column + start);
            }
            delimiters.Add(delimiter);
            EffectScriptV2Lexer.SkipWhitespace(text, ref offset);
            if (offset == text.Length)
            {
                break;
            }
            if (text[offset] != ',')
            {
                throw new EffectScriptException("Separate split delimiters with commas.", line, column + offset);
            }
            offset++;
        }
        return new(EffectScriptUnitKind.SPLIT) { Delimiters = delimiters.ToImmutable() };
    }

    private static int ParsePositiveInteger(string text, int line, int column)
    {
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var result) || result <= 0)
        {
            throw new EffectScriptException("Use a positive integer within the supported range.", line, column);
        }
        return result;
    }

    private static string ReadWord(string text, ref int offset)
    {
        var start = offset;
        while (offset < text.Length && !char.IsWhiteSpace(text[offset]))
        {
            offset++;
        }
        return text[start..offset];
    }

    private static Regex Pattern(string pattern)
    {
        return new(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    }
}
