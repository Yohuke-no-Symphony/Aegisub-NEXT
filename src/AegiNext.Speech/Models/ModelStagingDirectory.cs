namespace AegiNext.Speech;

internal sealed class ModelStagingDirectory(string root) : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateDirectory(Path.Combine(root, ".staging-" + Guid.NewGuid().ToString("N")));

    internal string Stage(string name) => Path.Combine(directory.FullName, name);

    public void Dispose() => directory.Delete(recursive: true);
}
