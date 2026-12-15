using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application.ColorTags;

/// <summary>Serially saves personal common markers. Only after the disk commit is successful will a new snapshot be released.</summary>
public sealed class SubtitleColorTagLibrary : IDisposable
{
    private readonly string filePath;
    private readonly ImmutableArray<SubtitleColorTag> defaults;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock lifetime = new();
    private SubtitleColorTagLibraryDocument snapshot = new();
    private bool loaded;
    private bool disposed;
    private int operations;

    /// <summary>The absolute path of the host being bound to, and the default definition used only when the file is missing.</summary>
    public SubtitleColorTagLibrary(string absoluteFilePath, ImmutableArray<SubtitleColorTag> defaults = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absoluteFilePath);
        if (!Path.IsPathFullyQualified(absoluteFilePath))
        {
            throw new ArgumentException("The path to the color tag library must be a local absolute path.", nameof(absoluteFilePath));
        }
        this.defaults = defaults.IsDefault ? [] : defaults;
        SubtitleColorTagValidator.Validate(this.defaults);
        filePath = Path.GetFullPath(absoluteFilePath);
    }

    public SubtitleColorTagLibraryDocument Snapshot => Volatile.Read(ref snapshot);

    /// <summary>Loaded the entire library. If only the files are missing, the default definitions used during construction will be saved. Existing empty libraries remain empty.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default)
    {
        return LoadAsync(defaults, cancellationToken);
    }

    /// <summary>Load the entire library, allowing the host to provide default definitions that are used only for initializing missing files, after determining the appropriate language for startup.</summary>
    public async Task LoadAsync(ImmutableArray<SubtitleColorTag> defaultTags, CancellationToken cancellationToken = default)
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ReadAsync(defaultTags, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Replace the entire personal database with a snapshot. If the commit fails, keep the disk and the published snapshot intact. The content remains the same, avoiding duplicate writes.</summary>
    public async Task ReplaceAsync(SubtitleColorTagLibraryDocument document, Action? beforeCommit = null,
        CancellationToken cancellationToken = default)
    {
        SubtitleColorTagStore.Validate(document);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (loaded && snapshot.Tags.SequenceEqual(document.Tags))
            {
                return;
            }
            await CommitAsync(document, beforeCommit, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Add or update personal definitions based on the stable identity, without modifying any project snapshots.</summary>
    public async Task UpsertAsync(SubtitleColorTag tag, CancellationToken cancellationToken = default)
    {
        SubtitleColorTagValidator.Validate(tag);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var index = FindIndex(tag.Id);
            if (index >= 0 && snapshot.Tags[index] == tag)
            {
                return;
            }
            var tags = index < 0 ? snapshot.Tags.Add(tag) : snapshot.Tags.SetItem(index, tag);
            await CommitAsync(snapshot with { Tags = tags }, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Delete the specified markers from the personal library. The independently defined elements in the saved project will remain unchanged.</summary>
    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var index = FindIndex(id);
            if (index >= 0)
            {
                await CommitAsync(snapshot with { Tags = snapshot.Tags.RemoveAt(index) }, null, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Exit();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (lifetime)
        {
            if (disposed)
            {
                return;
            }
            if (operations != 0)
            {
                throw new InvalidOperationException("The color tag library must be released after the operation is completed.");
            }
            disposed = true;
            gate.Dispose();
        }
    }

    private Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        return loaded ? Task.CompletedTask : ReadAsync(defaults, cancellationToken);
    }

    private async Task ReadAsync(ImmutableArray<SubtitleColorTag> defaultTags, CancellationToken cancellationToken)
    {
        SubtitleColorTagLibraryDocument document;
        try
        {
            document = await SubtitleColorTagStore.LoadAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            document = new() { Tags = defaultTags.IsDefault ? [] : defaultTags };
            await SubtitleColorTagStore.SaveAsync(document, filePath, cancellationToken).ConfigureAwait(false);
        }
        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref snapshot, document);
        loaded = true;
    }

    private async Task CommitAsync(SubtitleColorTagLibraryDocument document, Action? beforeCommit, CancellationToken cancellationToken)
    {
        await SubtitleColorTagStore.SaveAsync(document, filePath, beforeCommit, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref snapshot, document);
        loaded = true;
    }

    private int FindIndex(Guid id)
    {
        for (var index = 0; index < snapshot.Tags.Length; index++)
        {
            if (snapshot.Tags[index].Id == id)
            {
                return index;
            }
        }
        return -1;
    }

    private async Task EnterAsync(CancellationToken cancellationToken)
    {
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            operations++;
        }
        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            lock (lifetime)
            {
                operations--;
            }
            throw;
        }
    }

    private void Exit()
    {
        lock (lifetime)
        {
            gate.Release();
            operations--;
        }
    }
}
