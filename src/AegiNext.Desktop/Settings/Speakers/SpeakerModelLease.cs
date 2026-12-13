namespace AegiNext.Desktop.Settings.Speakers;

internal sealed class SpeakerModelLease(string segmentationPath, string embeddingPath, string? enrollmentPath,
    string? extractionPath, IReadOnlyList<FileStream> locks, string embeddingModelId) : IDisposable
{
    internal string EmbeddingModelId { get; } = embeddingModelId;
    internal string SegmentationPath { get; } = segmentationPath;
    internal string EmbeddingPath { get; } = embeddingPath;
    internal string? EnrollmentPath { get; } = enrollmentPath;
    internal string? ExtractionPath { get; } = extractionPath;

    public void Dispose()
    {
        foreach (var stream in locks)
        {
            stream.Dispose();
        }
    }
}
