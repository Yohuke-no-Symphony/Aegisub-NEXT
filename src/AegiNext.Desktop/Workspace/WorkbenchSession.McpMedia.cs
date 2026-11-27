using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Koumori;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private KoumoriPreview? mcpTimingPreview;

    internal McpMediaSource CaptureMcpMediaSource()
    {
        var document = editor.Snapshot;
        var snapshot = controller.Snapshot;
        if (closing || closeRequested || IsProjectBusy || document.Media is not { } binding || snapshot is
            { IsOpening: true } or { Error: not null } || snapshot.FilePath is not { } path ||
            snapshot.Duration is not { } duration || duration <= MediaTime.Zero || !workflow.IsPreviewBindingSynchronized())
        {
            throw new McpOperationException("media_unavailable", "The project must have a ready media binding with a known duration.");
        }

        var file = new FileInfo(path);
        if (!file.Exists)
        {
            throw new McpOperationException("media_unavailable", "The project's source media file is unavailable.");
        }

        return new(document, binding, path, projectDirectory,
            Path.Combine(PreferencesStore.DirectoryPath, "automation", "artifacts"), duration,
            projectGeneration, snapshot.Epoch, file.Length, file.LastWriteTimeUtc, Fonts.Catalog);
    }

    internal void VerifyMcpMediaSource(McpMediaSource source)
    {
        var snapshot = controller.Snapshot;
        var file = new FileInfo(source.SourcePath);
        if (closing || closeRequested || IsProjectBusy || projectGeneration != source.ProjectGeneration || snapshot.Epoch != source.MediaEpoch ||
            !PathsEqual(snapshot.FilePath, source.SourcePath) || editor.Snapshot.Media != source.Binding ||
            !workflow.IsPreviewBindingSynchronized() || !file.Exists || file.Length != source.FileLength || file.LastWriteTimeUtc != source.FileModified)
        {
            throw new McpOperationException("media_changed", "The project or source media changed during this request.");
        }
    }

    internal KoumoriPreview GetMcpTimingResult(Guid? requestedId = null)
    {
        if (mcpTimingPreview is not { } preview || requestedId is { } id && id != preview.ResultId ||
            !IsKoumoriAnalysisSourceCurrent(preview))
        {
            throw new McpOperationException("timing_result_unavailable", "No completed Koumori result matches the current project and media.");
        }

        return preview;
    }
}
