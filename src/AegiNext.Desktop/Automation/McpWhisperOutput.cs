using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed class McpWhisperOutput
{
    public JsonElement Result { get; init; }
    public List<McpSpeechSegment?>? Transcription { get; init; }

    internal static async Task<McpSpeechTranscript> ReadAsync(string path, MediaTimeRange range,
        CancellationToken cancellationToken)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
        var startTime = McpProjectTimeConverter.ToMicroseconds(range.Start);
        var endTime = McpProjectTimeConverter.ToMicroseconds(range.End);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new McpWhisperSegmentConverter(startTime, endTime, range.Duration, cancellationToken) }
        };
        try
        {
            var output = await JsonSerializer.DeserializeAsync<McpWhisperOutput>(input, options, cancellationToken).ConfigureAwait(false);
            if (output?.Transcription is not { } segments || output.Result.ValueKind != JsonValueKind.Object ||
                !output.Result.TryGetProperty("language", out var language) || language.ValueKind != JsonValueKind.String)
            {
                throw new JsonException();
            }

            return new(language.GetString()!, startTime, endTime, segments.OfType<McpSpeechSegment>().ToArray());
        }
        catch (JsonException)
        {
            throw new McpOperationException("speech_result_invalid", "Whisper returned an invalid transcription.");
        }
    }
}
