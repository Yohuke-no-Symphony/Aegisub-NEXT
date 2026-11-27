namespace AegiNext.Desktop.Automation;

internal sealed class McpMediaArtifactBatch : IDisposable
{
    private readonly string staging;
    private readonly string destination;
    private bool published;

    internal McpMediaArtifactBatch(string root)
    {
        var name = Guid.NewGuid().ToString("N");
        staging = Path.Combine(root, ".staging-" + name);
        destination = Path.Combine(root, name);
        Directory.CreateDirectory(staging);
    }

    internal string Stage(string filename) => Path.Combine(staging, filename);
    internal string GetPublishedPath(string filename) => Path.Combine(destination, filename);

    internal void Publish(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.Move(staging, destination);
        published = true;
    }

    public void Dispose()
    {
        if (!published)
        {
            Directory.Delete(staging, recursive: true);
        }
    }
}
