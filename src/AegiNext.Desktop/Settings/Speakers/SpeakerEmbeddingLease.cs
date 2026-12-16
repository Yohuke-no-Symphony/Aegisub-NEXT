namespace AegiNext.Desktop.Settings.Speakers;

internal sealed class SpeakerEmbeddingLease(string path, FileStream lease) : IDisposable
{
    internal string Path { get; } = path;

    public void Dispose() => lease.Dispose();
}
