using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed record McpMutationReceipt(string Fingerprint, Task<McpToolResult> Result);
