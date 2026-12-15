using AegiNext.Core.Projects;

namespace AegiNext.Export;

internal static class SubtitleMuxRequestValidator
{
    internal static void Validate(SubtitleMuxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProjectValidator.Validate(request.Project);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProjectDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.OutputPath);
        if (!Path.IsPathFullyQualified(request.ProjectDirectory) || !Path.IsPathFullyQualified(request.OutputPath))
        {
            throw new ArgumentException("The project directory and output files must use full paths.", nameof(request));
        }

        if (request.Project.Media is null || request.Project.Subtitles.IsEmpty)
        {
            throw new ArgumentException("To add subtitle, media binding is required, and there must be at least one project subtitle.", nameof(request));
        }

        if (request.Project.Media.VideoStreamIndex is null)
        {
            throw new ArgumentException("Audio-only media cannot be exported as video; bind a video file first.", nameof(request));
        }

        _ = SubtitleMuxCapabilities.GetSubtitleCodec(Path.GetExtension(request.OutputPath));
    }
}
