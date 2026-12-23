namespace AegiNext.Speech;

public sealed class SpeakerModelLease(string segmentationPath, string embeddingPath, string? enrollmentPath,
    string? extractionPath, IReadOnlyList<FileStream> locks, string embeddingModelId) : IDisposable
{
    public string EmbeddingModelId { get; } = embeddingModelId;
    public string SegmentationPath { get; } = segmentationPath;
    public string EmbeddingPath { get; } = embeddingPath;
    public string? EnrollmentPath { get; } = enrollmentPath;
    public string? ExtractionPath { get; } = extractionPath;

    public void Dispose()
    {
        foreach (var stream in locks)
        {
            stream.Dispose();
        }
    }
}
