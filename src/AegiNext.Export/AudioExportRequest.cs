using AegiNext.Core.Projects;

namespace AegiNext.Export;

/// <summary>Export the complete audio track that is bound to the project. This does not depend on the project's subtitle or video settings.</summary>
public sealed record AudioExportRequest(ProjectDocument Project, string ProjectDirectory, string OutputPath)
{
    public AudioFileFormat Format { get; init; } = AudioFileFormat.Copy;
    public int Bitrate { get; init; } = 192000;
    public string? FfmpegPath { get; init; }
    public string? WorkerPath { get; init; }
}
