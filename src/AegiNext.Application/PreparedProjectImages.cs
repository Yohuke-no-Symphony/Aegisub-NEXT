using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Result of preparing image resources: First, publish the files, then commit the project. After successful completion, accept the resources.</summary>
public sealed class PreparedProjectImages : IAsyncDisposable
{
    private readonly PreparedProjectResourceFiles files;

    internal PreparedProjectImages(ImmutableArray<ProjectAsset> assets, PreparedProjectResourceFiles files)
    {
        Assets = assets;
        this.files = files;
    }

    /// <summary>The complete image resources have not been registered in the project yet.</summary>
    public ImmutableArray<ProjectAsset> Assets { get; }

    /// <summary>Publish this managed file; release the lease when it has not been accepted, and roll back the new file.</summary>
    public Task CommitAsync(CancellationToken cancellationToken = default) => files.CommitAsync(cancellationToken);

    /// <summary>After the project editing and committing are successful, the file will be retained for use by the current project and for historical reference.</summary>
    public void Accept() => files.Accept();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => files.DisposeAsync();
}
