namespace AegiNext.Desktop.Automation;

internal sealed record McpSpeechToken(string Text, long? StartTimeUs, long? EndTimeUs, double? Probability);
