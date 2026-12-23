namespace AegiNext.Speech;

public sealed class SpeakerEmbeddingLease(string path, FileStream lease) : IDisposable
{
    public string Path { get; } = path;

    public void Dispose() => lease.Dispose();
}
