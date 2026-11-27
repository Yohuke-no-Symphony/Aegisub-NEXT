using AegiNext.Mcp.Protocol;

namespace AegiNext.Mcp;

internal sealed class McpDesktopPeer(McpPipeConnection connection, McpDesktopHello hello)
{
    internal McpPipeConnection Connection { get; } = connection;
    internal IReadOnlyList<McpToolDefinition> Tools { get; } = hello.Tools;
    internal McpRegistration Registration { get; set; } = hello.Registration;
}
