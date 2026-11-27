using System.Text.Json;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed record McpProjectTool(McpToolDefinition Definition,
    Func<WorkbenchSession, JsonElement, CancellationToken, Task<McpToolResult>> Execute);
