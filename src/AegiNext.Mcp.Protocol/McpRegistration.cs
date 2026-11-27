namespace AegiNext.Mcp.Protocol;

public sealed record McpRegistration(int Version, Guid InstanceId, int ProcessId, McpProjectDescription? Project);
