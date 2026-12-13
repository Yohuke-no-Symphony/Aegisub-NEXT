namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerAnalysisModels(string SegmentationPath, string EmbeddingPath, string? VoxLockEnrollPath, string? VoxLockChunkPath, string? EmbeddingModelId = null);
