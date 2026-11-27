using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed class McpDesktopJob(Guid id, string clientId, string toolName, CancellationTokenSource cancellation) : IDisposable
{
    internal Guid Id { get; } = id;
    internal string ClientId { get; } = clientId;
    internal string ToolName { get; } = toolName;
    internal string Status { get; set; } = "queued";
    internal McpToolResult? Result { get; set; }
    internal McpError? Error { get; set; }
    internal Task Completion { get; set; } = Task.CompletedTask;
    internal CancellationToken Token => cancellation.Token;

    internal void Cancel() => cancellation.Cancel();

    public void Dispose() => cancellation.Dispose();
}
