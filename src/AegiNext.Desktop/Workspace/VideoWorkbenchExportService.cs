using AegiNext.Export;

namespace AegiNext.Desktop.Workspace;

internal sealed class VideoWorkbenchExportService(VideoExporter exporter, SubtitleMuxExporter subtitleMuxExporter,
    AudioExporter audioExporter) : IWorkbenchExportService
{
    /// <summary>Rendered video export the immutable workbench project by independently exporting the worker.</summary>
    public Task<VideoExportResult> ExportAsync(VideoExportRequest request, IProgress<VideoExportProgress> progress,
        CancellationToken cancellationToken)
    {
        return exporter.ExportAsync(request, progress, cancellationToken);
    }

    public Task<VideoExportResult> ExportWithCommitAsync(VideoExportRequest request, IProgress<VideoExportProgress> progress,
        Action beforeCommit, CancellationToken cancellationToken) => exporter.ExportAsync(request, progress, beforeCommit, cancellationToken);

    public Task<SubtitleMuxResult> SubtitleMuxWithCommitAsync(SubtitleMuxRequest request, IProgress<SubtitleMuxProgress> progress,
        Action beforeCommit, CancellationToken cancellationToken)
    {
        return subtitleMuxExporter.ExportAsync(request, progress, beforeCommit, cancellationToken);
    }

    /// <summary>Export the complete audio track bound to the frozen project through an independent worker.</summary>
    public Task<AudioExportResult> AudioExportWithCommitAsync(AudioExportRequest request, IProgress<AudioExportProgress> progress,
        Action beforeCommit, CancellationToken cancellationToken)
    {
        return audioExporter.ExportAsync(request, progress, beforeCommit, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
