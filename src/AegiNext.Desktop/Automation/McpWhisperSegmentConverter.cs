using System.Text.Json;
using System.Text.Json.Serialization;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Automation;

internal sealed class McpWhisperSegmentConverter(long originUs, long limitUs, MediaTime context, CancellationToken cancellationToken)
    : JsonConverter<McpSpeechSegment>
{
    public override bool HandleNull => true;

    public override McpSpeechSegment? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var document = JsonDocument.ParseValue(ref reader);
        var segment = document.RootElement;
        if (segment.ValueKind != JsonValueKind.Object || !segment.TryGetProperty("text", out var text) ||
            text.ValueKind != JsonValueKind.String || !TryReadOffsets(segment, out var from, out var to))
        {
            throw new JsonException();
        }

        var start = ToProjectTime(from);
        var end = ToProjectTime(to);
        var line = text.GetString()!.Trim();
        if (start >= end || line.Length == 0)
        {
            return null;
        }

        return McpSpeechSegment.Create(start, end, line, ReadTokens(segment, line, start, end), context);
    }

    private IReadOnlyList<McpSpeechToken> ReadTokens(JsonElement segment, string line, long start, long end)
    {
        if (!segment.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var entries = new List<McpSpeechToken>(tokens.GetArrayLength());
        foreach (var token in tokens.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (token.ValueKind != JsonValueKind.Object || !token.TryGetProperty("text", out var value) ||
                value.ValueKind != JsonValueKind.String)
            {
                return [];
            }

            var text = value.GetString()!;
            if (text.Length == 0 || text.StartsWith("[_", StringComparison.Ordinal) && text.EndsWith(']'))
            {
                continue;
            }
            long? tokenStart = null;
            long? tokenEnd = null;
            if (TryReadOffsets(token, out var from, out var to) && from >= 0)
            {
                var left = Math.Max(start, ToProjectTime(from));
                var right = Math.Min(end, ToProjectTime(to));
                if (left < right)
                {
                    tokenStart = left;
                    tokenEnd = right;
                }
            }
            double? probability = token.TryGetProperty("p", out var p) && p.ValueKind == JsonValueKind.Number &&
                p.TryGetDouble(out var number) && number is >= 0 and <= 1 ? number : null;
            entries.Add(new(text, tokenStart, tokenEnd, probability));
        }

        return string.Concat(entries.Select(entry => entry.Text)).Trim() == line ? entries : [];
    }

    private long ToProjectTime(long milliseconds) => originUs + (long)Math.Clamp(milliseconds * 1000m, 0, limitUs - originUs);

    private static bool TryReadOffsets(JsonElement value, out long fromMs, out long toMs)
    {
        fromMs = toMs = 0;
        return value.TryGetProperty("offsets", out var offsets) && offsets.ValueKind == JsonValueKind.Object &&
            offsets.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.Number && from.TryGetInt64(out fromMs) &&
            offsets.TryGetProperty("to", out var to) && to.ValueKind == JsonValueKind.Number && to.TryGetInt64(out toMs);
    }

    public override void Write(Utf8JsonWriter writer, McpSpeechSegment value, JsonSerializerOptions options) =>
        throw new NotSupportedException();
}
