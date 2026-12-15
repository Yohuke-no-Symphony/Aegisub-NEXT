using System.Security.Cryptography;

namespace AegiNext.Application;

/// <summary>Manage the temporary storage, publication, and acceptance of entire batches of merged resources. After editing, the accepted resources are still retained for re-reading purposes.</summary>
internal sealed class PreparedProjectResourceFiles : IAsyncDisposable
{
    private readonly IReadOnlyList<ProjectMergeResourceFile> files;
    private readonly string destinationDirectory;
    private readonly string stagingDirectory;
    private readonly Dictionary<string, string> createdFiles = new(StringComparer.Ordinal);
    private readonly List<FileStream> readLeases = [];
    private readonly Lock lifecycle = new();
    private bool destinationDirectoryCreated;
    private readonly List<string> createdDirectories = [];
    private bool operationRunning;
    private bool committed;
    private bool accepted;
    private bool failed;
    private bool disposed;

    internal PreparedProjectResourceFiles(IReadOnlyList<ProjectMergeResourceFile> files, string destinationDirectory, string stagingDirectory)
    {
        this.files = files;
        this.destinationDirectory = destinationDirectory;
        this.stagingDirectory = stagingDirectory;
    }

    /// <summary>Validate and atomically publish the entire batch of files; if there is a failure, roll back the newly created files. Existing files will remain intact.</summary>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (operationRunning || failed)
            {
                throw new InvalidOperationException("The process of merging resource leases is in progress, or it has failed.");
            }
            if (committed)
            {
                return;
            }

            operationRunning = true;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Count > 0)
            {
                ProjectMergeResources.RejectSymbolicLink(destinationDirectory);
                destinationDirectoryCreated = !Directory.Exists(destinationDirectory);
                Directory.CreateDirectory(destinationDirectory);
                foreach (var file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AegiNext.Core.Projects.ProjectValidator.ValidateRelativePath(file.RelativePath);
                    var directory = destinationDirectory;
                    foreach (var component in file.RelativePath.Split('/')[..^1])
                    {
                        directory = Path.Combine(directory, component);
                        ProjectMergeResources.RejectSymbolicLink(directory);
                        if (!Directory.Exists(directory))
                        {
                            Directory.CreateDirectory(directory);
                            createdDirectories.Add(directory);
                        }
                        ProjectMergeResources.RejectSymbolicLink(directory);
                    }
                    await PublishAsync(file, directory, cancellationToken).ConfigureAwait(false);
                }

                for (var index = 0; index < files.Count; index++)
                {
                    await VerifyAsync(readLeases[index], files[index].Sha256, cancellationToken).ConfigureAwait(false);
                    ProjectMergeResources.RejectSymbolicLink(readLeases[index].Name);
                    await using var current = new FileStream(readLeases[index].Name, FileMode.Open, FileAccess.Read,
                        FileShare.Read, 65536, true);
                    await VerifyAsync(current, files[index].Sha256, cancellationToken).ConfigureAwait(false);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            lock (lifecycle)
            {
                committed = true;
            }
        }
        catch (Exception error)
        {
            lock (lifecycle)
            {
                failed = true;
            }

            try
            {
                await CleanupAsync().ConfigureAwait(false);
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException("Failed to merge resources. An error occurred when rolling back the files as well.", error, cleanupError);
            }

            throw;
        }
        finally
        {
            lock (lifecycle)
            {
                operationRunning = false;
            }
        }
    }

    /// <summary>After the project editing transaction is successfully applied, the published file can continue to serve the current snapshot and the undo history.</summary>
    public void Accept()
    {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (operationRunning || !committed || failed)
            {
                throw new InvalidOperationException("Only those merged resources that have been successfully published can be accepted.");
            }

            accepted = true;
        }
    }

    /// <summary>Released read leases and temporarily stored files. Only the target files that were actually created during this process are cleared when they haven't been accepted yet.</summary>
    public async ValueTask DisposeAsync()
    {
        lock (lifecycle)
        {
            if (disposed)
            {
                return;
            }
            if (operationRunning)
            {
                throw new InvalidOperationException("The resources are being merged and are not available for release at this time.");
            }

            operationRunning = true;
        }

        try
        {
            await CleanupAsync().ConfigureAwait(false);
            lock (lifecycle)
            {
                disposed = true;
            }
        }
        finally
        {
            lock (lifecycle)
            {
                operationRunning = false;
            }
        }
    }

    private async Task PublishAsync(ProjectMergeResourceFile file, string directory, CancellationToken cancellationToken)
    {
        ProjectMergeResources.RejectSymbolicLink(directory);
        var destination = Path.Combine(destinationDirectory, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        ProjectMergeResources.RejectSymbolicLink(destination);
        if (!File.Exists(destination))
        {
            var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
            try
            {
                var source = Path.Combine(stagingDirectory, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                                 65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
                {
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                    await VerifyAsync(output, file.Sha256, cancellationToken).ConfigureAwait(false);
                    output.Flush(true);
                }

                cancellationToken.ThrowIfCancellationRequested();
                ProjectMergeResources.RejectSymbolicLink(directory);
                ProjectMergeResources.RejectSymbolicLink(destination);
                try
                {
                    File.Move(temporary, destination);
                    createdFiles.Add(destination, file.Sha256);
                }
                catch (IOException) when (File.Exists(destination))
                {
                    ProjectMergeResources.RejectSymbolicLink(destination);
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        var lease = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        readLeases.Add(lease);
        await VerifyAsync(lease, file.Sha256, cancellationToken).ConfigureAwait(false);
    }

    private static async Task VerifyAsync(FileStream stream, string expected, CancellationToken cancellationToken)
    {
        stream.Position = 0;
        var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        if (!string.Equals(digest, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("There already exists resources with the same name but different contents.");
        }

        stream.Position = 0;
    }

    private async Task CleanupAsync()
    {
        var errors = new List<Exception>();
        foreach (var lease in readLeases)
        {
            try
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }
        readLeases.Clear();

        if (!accepted)
        {
            foreach (var (path, digest) in createdFiles.ToArray())
            {
                try
                {
                    ProjectMergeResources.RejectSymbolicLink(Path.GetDirectoryName(path)!);
                    ProjectMergeResources.RejectSymbolicLink(path);
                    if (File.Exists(path))
                    {
                        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 65536, true);
                        await VerifyAsync(stream, digest, CancellationToken.None).ConfigureAwait(false);
                    }
                    File.Delete(path);
                    createdFiles.Remove(path);
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            foreach (var directory in createdDirectories.AsEnumerable().Reverse())
            {
                try
                {
                    ProjectMergeResources.RejectSymbolicLink(directory);
                    if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            if (destinationDirectoryCreated && Directory.Exists(destinationDirectory))
            {
                try
                {
                    ProjectMergeResources.RejectSymbolicLink(destinationDirectory);
                    if (!Directory.EnumerateFileSystemEntries(destinationDirectory).Any())
                    {
                        Directory.Delete(destinationDirectory);
                    }
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }
        }

        try
        {
            if (Directory.Exists(stagingDirectory))
            {
                Directory.Delete(stagingDirectory, true);
            }
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        if (errors.Count > 0)
        {
            throw new AggregateException("The process of merging resources and clearing them up failed to complete completely.", errors);
        }
    }
}
