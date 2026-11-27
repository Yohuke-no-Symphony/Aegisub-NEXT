namespace AegiNext.Mcp.Protocol;

public sealed record McpProjectDescription(Guid ProjectId, string Name, string? Path, long Revision, bool HasUnsavedChanges);
