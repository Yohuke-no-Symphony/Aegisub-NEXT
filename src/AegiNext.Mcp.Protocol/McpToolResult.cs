using System.Text.Json;

namespace AegiNext.Mcp.Protocol;

public sealed record McpToolResult(JsonElement Data, McpImage[]? Images = null, McpAudio? Audio = null)
{
    public static McpToolResult From<T>(T value) => new(JsonSerializer.SerializeToElement(value, McpJson.Options));
}
