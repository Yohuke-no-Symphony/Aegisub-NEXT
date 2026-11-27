namespace AegiNext.Desktop.Workspace;

internal sealed partial class ProjectWorkflowCoordinator
{
    internal Task<bool> ImportMcpSubtitlesAsync(string path, SubtitleExchangeFormat format, Guid? trackId, Guid? presetId,
        McpSubtitleConversion conversion, CancellationToken cancellationToken)
    {
        var captured = session.Editor.Snapshot;
        var fontLoading = format == SubtitleExchangeFormat.ASS ? session.Fonts.EnsureLoadedAsync() : Task.CompletedTask;
        return session.SubmitMcpProjectTaskAsync(new ImportSubtitlesTask(session, this, path, format, captured,
            session.TaskInputRevision, trackId, presetId, fontLoading, conversion), cancellationToken);
    }

    internal async Task ExportMcpSubtitlesAsync(string path, SubtitleExchangeFormat format, McpSubtitleConversion conversion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = WithCurrentPlaybackOrigin(session.DocumentSnapshot);
        var handle = session.ApplicationContext.Tasks.Submit(new ExportSubtitlesTask(session, this, path, document, format, conversion));
        using var registration = cancellationToken.Register(() => handle.RequestCancel());
        await handle.Completion;
    }
}
