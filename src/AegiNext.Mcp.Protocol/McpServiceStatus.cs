namespace AegiNext.Mcp.Protocol;

public sealed record McpServiceStatus(McpPreferences Preferences, bool Listening, string? Error,
    IReadOnlyList<McpRegisteredClient> Clients);
