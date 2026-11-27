namespace AegiNext.Mcp.Protocol;

public sealed record McpDesktopHello(McpRegistration Registration, IReadOnlyList<McpToolDefinition> Tools);
