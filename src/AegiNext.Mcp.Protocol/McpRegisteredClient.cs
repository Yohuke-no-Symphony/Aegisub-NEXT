namespace AegiNext.Mcp.Protocol;

public sealed record McpRegisteredClient(string ClientId, int Port, bool HasConnected);
