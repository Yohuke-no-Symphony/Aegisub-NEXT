namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerVoiceTemplate(Guid RoleId, string Name, Guid ModelVersionId, float[] Centroid,
    float[][] Embeddings, string[] SampleHashes, string[] AvailableHashes, double?[]? PeerScores = null);
