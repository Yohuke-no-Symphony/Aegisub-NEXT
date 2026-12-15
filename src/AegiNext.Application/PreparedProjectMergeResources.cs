namespace AegiNext.Application;

/// <summary>Manage the temporary storage, publication, and acceptance of merged resources. Edit and retain accepted files for subsequent use.</summary>
public sealed class PreparedProjectMergeResources : IAsyncDisposable
{
    private readonly PreparedProjectResourceFiles files;

    internal PreparedProjectMergeResources(IReadOnlyList<ProjectMergeSource> sources,
        IReadOnlyList<ProjectMergeResourceFile> resources, string destinationDirectory, string stagingDirectory)
    {
        Sources = sources;
        files = new(resources, destinationDirectory, stagingDirectory);
    }

    /// <summary>The resource path has been prepared as the source snapshot of the target project position.</summary>
    public IReadOnlyList<ProjectMergeSource> Sources { get; }

    /// <summary>If there is a failure in releasing atomic resources, the newly created file will be rolled back.</summary>
    public Task CommitAsync(CancellationToken cancellationToken = default) => files.CommitAsync(cancellationToken);

    /// <summary>Accept the file after successfully editing the project.</summary>
    public void Accept() => files.Accept();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => files.DisposeAsync();
}
