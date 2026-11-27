using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Export;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    internal void EnsureMcpProjectEditAllowed() => VerifyMcpWrite(TaskInputRevision);

    internal bool IsMcpProjectInputCurrent(ProjectDocument source, long revision) =>
        !closing && !closeRequested && !IsUpdating && !HasProjectDrafts && SceneEditing.GestureTarget is null &&
        ViewModel.Timeline.TimingPreview is null && ReferenceEquals(source, editor.Snapshot) && revision == TaskInputRevision;

    internal Task<ProjectDocument> ApplyPreparedMcpProjectEditAsync(string taskName, string undoLabel,
        Func<CancellationToken, Task<ProjectDocument>> prepare, ProjectDocument source, CancellationToken cancellationToken)
    {
        return SubmitMcpProjectTaskAsync(new McpPreparedProjectEditTask(this, taskName, undoLabel, prepare, source,
            TaskInputRevision), cancellationToken);
    }

    internal async Task<TResult> SubmitMcpProjectTaskAsync<TResult>(AegiTask<TResult> task, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var handle = applicationContext.Tasks.Submit(task);
        using var registration = cancellationToken.Register(() => handle.RequestCancel());
        return await handle.Completion;
    }

    internal Task<bool> BindMcpMediaAsync(string path, CancellationToken cancellationToken) =>
        SubmitMcpProjectTaskAsync(new SwitchProjectMediaTask(this, workflow, path, true, automation: true), cancellationToken);

    internal Task<AegiNext.Application.ProjectMergeResult> MergeMcpProjectsAsync(string[] paths, CancellationToken cancellationToken) =>
        SubmitMcpProjectTaskAsync(new MergeProjectsTask(this, workflow, editor.Snapshot, ProjectDirectory, paths, TaskInputRevision,
            automation: true), cancellationToken);

    internal Task<VideoExportResult> ExportMcpVideoAsync(VideoExportRequest request, CancellationToken cancellationToken) =>
        export.StartMcpExportAsync(new VideoExportTask(this, export, request, controller.Snapshot.Duration), cancellationToken);

    internal Task<AudioExportResult> ExportMcpAudioAsync(AudioExportRequest request, CancellationToken cancellationToken) =>
        export.StartMcpExportAsync(new AudioExportTask(this, export, request), cancellationToken);

    internal Task<SubtitleMuxResult> ExportMcpSubtitleMuxAsync(SubtitleMuxRequest request, CancellationToken cancellationToken) =>
        export.StartMcpExportAsync(new SubtitleMuxTask(this, export, request), cancellationToken);

    internal Task<bool> ImportMcpSubtitlesAsync(string path, SubtitleExchangeFormat format, Guid? trackId, Guid? presetId,
        McpSubtitleConversion conversion, CancellationToken cancellationToken) =>
        workflow.ImportMcpSubtitlesAsync(path, format, trackId, presetId, conversion, cancellationToken);

    internal Task ExportMcpSubtitlesAsync(string path, SubtitleExchangeFormat format, McpSubtitleConversion conversion,
        CancellationToken cancellationToken) => workflow.ExportMcpSubtitlesAsync(path, format, conversion, cancellationToken);

    internal async Task SetMcpPlaybackAsync(bool playing, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = controller.Snapshot;
        if (snapshot.FilePath is null || snapshot.IsOpening || snapshot.Error is not null)
        {
            throw new McpOperationException("media_not_ready", "Open media before controlling the preview.");
        }
        if (snapshot.AudioAuditionActive)
        {
            await controller.ClearPlaybackRangeAsync();
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (playback.IsPlaybackRequested != playing)
        {
            await playback.TogglePlaybackAsync();
        }
        if (controller.Snapshot.Error is { } error)
        {
            throw error;
        }
    }

    internal async Task SeekMcpPreviewAsync(MediaTime time, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = controller.Snapshot;
        if (snapshot.FilePath is null || snapshot.IsOpening || snapshot.Error is not null)
        {
            throw new McpOperationException("media_not_ready", "Open media before seeking the preview.");
        }
        if (time < MediaTime.Zero || snapshot.Duration is { } duration && time > duration)
        {
            throw new McpOperationException("invalid_arguments", "Time lies outside the project media.");
        }
        ViewModel.Timeline.ResumePlaybackFollow();
        playback.Invalidate();
        await controller.SeekAsync((snapshot.Start ?? MediaTime.Zero) + time);
        if (controller.Snapshot.Error is { } error)
        {
            throw error;
        }
    }

    internal Task AuditionMcpRangeAsync(MediaTime start, MediaTime end, CancellationToken cancellationToken)
    {
        var snapshot = controller.Snapshot;
        if (snapshot.FilePath is null || snapshot.IsOpening || !snapshot.AudioAvailable || snapshot.Error is not null)
        {
            throw new McpOperationException("media_not_ready", "Open media with audio before auditioning.");
        }
        if (start < MediaTime.Zero || end <= start || snapshot.Duration is { } duration && end > duration)
        {
            throw new McpOperationException("invalid_arguments", "The audition interval lies outside the project media.");
        }
        var origin = snapshot.Start ?? MediaTime.Zero;
        ViewModel.Timeline.ResumePlaybackFollow();
        playback.Invalidate();
        return controller.PlayAudioRangeAsync(origin + start, origin + end, cancellationToken);
    }
}
