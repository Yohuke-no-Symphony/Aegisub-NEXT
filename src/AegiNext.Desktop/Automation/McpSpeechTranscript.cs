namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeechTranscript(string Language, long StartTimeUs, long EndTimeUs, IReadOnlyList<McpSpeechSegment> Segments)
{
    public Guid? ResultId { get; init; }
    public Guid? TurnId { get; init; }
    public Guid? SpeakerId { get; init; }
    public string? Source { get; init; }
    public string? ModelId { get; init; }
    public string? ModelName { get; init; }
    public string? ComputeBackend { get; init; }
    public string? ComputeFallbackReason { get; init; }
}
