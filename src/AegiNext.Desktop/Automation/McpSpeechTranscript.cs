using System.Buffers;
using AegiNext.Inference;
using System.Text.Json;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeechTranscript(string Language, long StartTimeUs, long EndTimeUs, IReadOnlyList<McpSpeechSegment> Segments)
{
    private const int MAX_INLINE_TRANSCRIPT_BYTES = 128 * 1024;

    public bool RangeClamped { get; init; }
    public Guid? ResultId { get; init; }
    public Guid? TurnId { get; init; }
    public Guid? SpeakerId { get; init; }
    public string? Source { get; init; }
    public string? ModelId { get; init; }
    public string? ModelName { get; init; }
    public string? ComputeBackend { get; init; }
    public StageExecution? EncoderExecution { get; init; }
    public string? ComputeFallbackReason { get; init; }

    internal IReadOnlyList<McpSpeechSegment> TakeInlineSegments(bool includeTokens)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        var remaining = MAX_INLINE_TRANSCRIPT_BYTES - 2;
        var preview = new List<McpSpeechSegment>();
        foreach (var segment in Segments)
        {
            var item = includeTokens ? segment : segment with { Tokens = null };
            JsonSerializer.Serialize(writer, item, McpJson.Options);
            remaining -= buffer.WrittenCount;
            if (remaining < 0)
            {
                break;
            }
            preview.Add(item);
            remaining--;
            buffer.ResetWrittenCount();
            writer.Reset(buffer);
        }

        return preview;
    }
}
