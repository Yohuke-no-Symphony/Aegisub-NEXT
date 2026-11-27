namespace AegiNext.Mcp.Protocol;

public sealed class McpOperationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
