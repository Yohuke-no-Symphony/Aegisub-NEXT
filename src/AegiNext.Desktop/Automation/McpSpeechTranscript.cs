namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeechTranscript(string Language, long StartTimeUs, long EndTimeUs, IReadOnlyList<McpSpeechSegment> Segments);
