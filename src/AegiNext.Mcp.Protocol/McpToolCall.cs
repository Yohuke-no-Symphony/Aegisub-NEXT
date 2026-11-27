using System.Text.Json;

namespace AegiNext.Mcp.Protocol;

public sealed record McpToolCall(string ClientId, string Name, JsonElement Arguments);
