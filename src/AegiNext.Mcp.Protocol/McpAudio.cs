namespace AegiNext.Mcp.Protocol;

/// <summary>Short audio clips that are transmitted along with the tool results.</summary>
public sealed record McpAudio(string MimeType, byte[] Data);
