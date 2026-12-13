using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Koumori;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private KoumoriPreview? mcpTimingPreview;
    private KoumoriPreview? speakerTimingPreview;

    internal MediaTime? GetMcpMediaDuration(VideoPreviewSnapshot snapshot)
    {
        return editor.Snapshot.Media is not null && snapshot is { IsOpening: false, Error: null, FilePath: not null } &&
            snapshot.Duration is { } duration && duration > MediaTime.Zero && workflow.IsPreviewBindingSynchronized()
            ? duration : null;
    }

    internal McpMediaSource CaptureMcpMediaSource()
    {
        var document = editor.Snapshot;
        var snapshot = controller.Snapshot;
        if (closing || closeRequested || IsProjectBusy || document.Media is not { } binding ||
            snapshot.FilePath is not { } path || GetMcpMediaDuration(snapshot) is not { } duration)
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
        if (mcpTimingPreview is { } primary && Matches(primary))
        {
            return primary;
        }
        if (speakerTimingPreview is { } selected && Matches(selected))
        {
            return selected;
        }
        throw new McpOperationException("timing_result_unavailable", "No completed Koumori result matches the current project and media.");

        bool Matches(KoumoriPreview preview) =>
            (!requestedId.HasValue || requestedId == preview.ResultId) && IsKoumoriAnalysisSourceCurrent(preview);
    }
}
