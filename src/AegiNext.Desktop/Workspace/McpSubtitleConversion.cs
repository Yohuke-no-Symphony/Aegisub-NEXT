using System.Collections.Immutable;
using AegiNext.Mcp.Protocol;
using AegiNext.SubtitleFormats;

namespace AegiNext.Desktop.Workspace;

internal sealed class McpSubtitleConversion(bool acceptConversionLosses)
{
    internal ImmutableArray<SubtitleFormatDiagnostic> Diagnostics { get; private set; } = [];

    internal Task<bool> Review(ImmutableArray<SubtitleFormatDiagnostic> diagnostics)
    {
        Diagnostics = diagnostics;
        if (!diagnostics.IsEmpty && !acceptConversionLosses)
        {
            throw new McpOperationException("conversion_confirmation_required", string.Join("\n", diagnostics.Select(value => value.Message)));
        }
        return Task.FromResult(true);
    }
}
