using AegiNext.Core.Projects;

namespace AegiNext.Export;

internal static class AudioExportRequestValidator
{
    internal static void Validate(AudioExportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ProjectValidator.Validate(request.Project);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ProjectDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.OutputPath);
        if (!Path.IsPathFullyQualified(request.ProjectDirectory) || !Path.IsPathFullyQualified(request.OutputPath))
        {
            throw new ArgumentException("The project directory and output files must use full paths.", nameof(request));
        }

        if (request.Project.Media is null)
        {
            throw new ArgumentException("Exporting audio tracks requires binding the source media.", nameof(request));
        }

        AudioExportCapabilities.ValidateOptions(request.Format, request.Bitrate);
        if (!Path.GetExtension(request.OutputPath).Equals(AudioExportCapabilities.GetExtension(request.Format), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The file extension of the output file does not match the audio format.", nameof(request));
        }
    }
}
