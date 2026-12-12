using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerWhisperTranscriptReader
{
    internal static async Task<IReadOnlyList<SpeakerRecognizedSegment>> ReadAsync(string path, MediaTimeRange range, CancellationToken token)
    {
        await using var input = File.OpenRead(path);
        try
        {
            using var document = await JsonDocument.ParseAsync(input, cancellationToken: token).ConfigureAwait(false);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("transcription", out var segments) ||
                segments.ValueKind != JsonValueKind.Array)
            {
                throw InvalidTranscript();
            }

            var rangeStart = range.Start.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
            var rangeEnd = range.End.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
            var result = new List<SpeakerRecognizedSegment>();
            foreach (var segment in segments.EnumerateArray())
            {
                token.ThrowIfCancellationRequested();
                if (segment.ValueKind != JsonValueKind.Object || ReadText(segment) is not { } text ||
                    ReadOffset(segment, "from") is not { } from || ReadOffset(segment, "to") is not { } to)
                {
                    throw InvalidTranscript();
                }

                var start = Absolute(from, rangeStart, rangeEnd);
                var end = Absolute(to, rangeStart, rangeEnd);
                if (start < end && !string.IsNullOrWhiteSpace(text))
                {
                    result.Add(new(start, end, text.Trim()) { Tokens = ReadTokens(segment, text, rangeStart, start, end) });
                }
            }
            return result;
        }
        catch (JsonException)
        {
            throw InvalidTranscript();
        }
    }

    private static IReadOnlyList<SpeakerRecognizedToken> ReadTokens(JsonElement segment, string segmentText, long origin, long start, long end)
    {
        if (!segment.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<SpeakerRecognizedToken>();
        var alignment = new List<long?>();
        foreach (var token in tokens.EnumerateArray())
        {
            if (token.ValueKind != JsonValueKind.Object || ReadText(token) is not { Length: > 0 } text ||
                text.StartsWith("[_", StringComparison.Ordinal) && text.EndsWith(']'))
            {
                continue;
            }

            long? from = ReadOffset(token, "from") is { } fromOffset ? Math.Clamp(Absolute(fromOffset, origin, end), start, end) : null;
            long? to = ReadOffset(token, "to") is { } toOffset ? Math.Clamp(Absolute(toOffset, origin, end), start, end) : null;
            double? probability = token.TryGetProperty("p", out var value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetDouble(out var parsed) && parsed is >= 0 and <= 1 ? parsed : null;
            result.Add(new(text, from, to, probability));
            alignment.Add(ReadNumber(token, "t_dtw") is { } centiseconds && centiseconds is >= 0 and <= long.MaxValue / 10
                ? Math.Clamp(Absolute(centiseconds * 10, origin, end), start, end) : null);
        }

        if (!string.Equals(string.Concat(result.Select(token => token.Text)).Trim(), segmentText.Trim(), StringComparison.Ordinal))
        {
            return [];
        }

        if (alignment.Count > 1 && alignment.All(time => time.HasValue) && alignment[0] < alignment[^1] && alignment[^1] < end &&
            alignment.Zip(alignment.Skip(1)).All(pair => pair.First <= pair.Second))
        {
            for (var index = 0; index < result.Count; index++)
            {
                result[index] = result[index] with { StartTimeUs = alignment[index], EndTimeUs = index + 1 < result.Count ? alignment[index + 1] : end };
            }
        }
        return result;
    }

    private static string? ReadText(JsonElement value) =>
        value.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;

    private static long? ReadOffset(JsonElement value, string name) =>
        value.TryGetProperty("offsets", out var offsets) && offsets.ValueKind == JsonValueKind.Object ? ReadNumber(offsets, name) : null;

    private static long? ReadNumber(JsonElement value, string name) =>
        value.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt64(out var result) ? result : null;

    private static long Absolute(long milliseconds, long origin, long end) =>
        origin + (long)Math.Clamp(milliseconds * 1000m, 0, end - origin);

    private static McpOperationException InvalidTranscript() => new("speech_result_invalid", "Whisper returned an invalid transcription.");
}
