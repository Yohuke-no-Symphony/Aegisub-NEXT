namespace AegiNext.Mcp.Protocol;

/// <summary>随工具结果传输的短音频片段。</summary>
public sealed record McpAudio(string MimeType, byte[] Data);
