using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>The complete result of saving as a new file is ready. The managed resources released can be rolled back before the project file is saved successfully.</summary>
public sealed class PreparedProjectRelocation : IAsyncDisposable
{
    private readonly PreparedProjectResourceFiles files;

    internal PreparedProjectRelocation(ProjectDocument snapshot, PreparedProjectResourceFiles files)
    {
        Snapshot = snapshot;
        this.files = files;
    }

    /// <summary>The project snapshot has been relocated to the target directory; the managed resource path remains compatible.</summary>
    public ProjectDocument Snapshot { get; }

    /// <summary>Roll back the entire batch of resources; release them when they fail or are not yet accepted. Also, roll back this new file.</summary>
    public Task CommitAsync(CancellationToken cancellationToken = default) => files.CommitAsync(cancellationToken);

    /// <summary>After the project file is saved, the published resources will be retained.</summary>
    public void Accept() => files.Accept();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => files.DisposeAsync();
}
