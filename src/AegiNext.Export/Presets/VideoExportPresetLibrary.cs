using System.Collections.Immutable;

namespace AegiNext.Export.Presets;

/// <summary>A personal rendered video export preset for serial persistence; publishes a new immutable snapshot after the disk commit is successful.</summary>
public sealed class VideoExportPresetLibrary : IDisposable
{
    private readonly string filePath;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock lifetime = new();
    private VideoExportPresetCollection snapshot = new();
    private bool disposed;
    private bool loaded;
    private int operations;

    /// <summary>Uses the absolute library file path injected by the host. This approach does not depend on the current working directory.</summary>
    public VideoExportPresetLibrary(string absoluteFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absoluteFilePath);
        if (!Path.IsPathFullyQualified(absoluteFilePath))
        {
            throw new ArgumentException("The video export preset library path must be an absolute local path.", nameof(absoluteFilePath));
        }

        filePath = Path.GetFullPath(absoluteFilePath);
    }

    public VideoExportPresetCollection Snapshot => Volatile.Read(ref snapshot);

    /// <summary>Load the local library completely; if it does not exist, publish an empty library. Damaged files will be retained as the last successful snapshot.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Add or modify presets based on the identity; reject the operation if there are illegal parameters or the name conflicts with other presets.</summary>
    public async Task UpsertAsync(VideoExportPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var index = FindIndex(preset.Id);
            var items = index < 0 ? snapshot.Presets.Add(preset) : snapshot.Presets.SetItem(index, preset);
            await CommitAsync(snapshot with { Presets = items }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Delete existing presets; retain the current database when the commit fails or the identity does not exist.</summary>
    public Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return RemoveAsync([id], cancellationToken);
    }

    /// <summary>Fix and deduplicate all identities; commit the changes after complete verification. If there is a failure or cancellation, do not delete only some of the data.</summary>
    public async Task RemoveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selection = ids.ToHashSet();
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (selection.Count == 0)
            {
                return;
            }

            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot.Presets.Count(preset => selection.Contains(preset.Id)) != selection.Count)
            {
                throw new InvalidDataException("The video export preset to delete does not exist.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var items = snapshot.Presets.Where(preset => !selection.Contains(preset.Id)).ToImmutableArray();
            await CommitAsync(snapshot with { Presets = items }, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Import all documents into one exchange folder. In cases where there are conflicts between identities, names, or content, the existing databases will be retained.</summary>
    public Task ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        return ImportAsync([path], cancellationToken);
    }

    /// <summary>After reading and verifying all inputs, commit them once. If any file fails, encounters conflicts, or is canceled, none of the data will be stored partially.</summary>
    public async Task ImportAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var inputs = paths.ToArray();
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (inputs.Length == 0)
            {
                return;
            }

            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var items = snapshot.Presets;
            foreach (var path in inputs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var imported = await VideoExportPresetStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
                items = items.AddRange(imported.Presets);
                VideoExportPresetValidator.Validate(snapshot with { Presets = items });
            }

            if (items == snapshot.Presets)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await CommitAsync(snapshot with { Presets = items }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Export all or explicitly selected presets; the exported content cannot be written back to the current library file.</summary>
    public async Task ExportAsync(string path, IEnumerable<Guid>? ids = null,
        CancellationToken cancellationToken = default)
    {
        var destination = GetExportDestination(path);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var exported = snapshot;
            if (ids is not null)
            {
                var selection = ids.ToHashSet();
                var selected = snapshot.Presets.Where(preset => selection.Contains(preset.Id)).ToImmutableArray();
                if (selected.Length != selection.Count)
                {
                    throw new InvalidDataException("The video export preset to export does not exist.");
                }

                exported = snapshot with { Presets = selected };
            }

            await VideoExportPresetStore.SaveAsync(exported, destination, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Export the previously captured preset as an independent document. Do not modify the current library, and do not allow overwriting of the library files.</summary>
    public Task ExportPresetAsync(VideoExportPreset preset, string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return ExportPresetsAsync([preset], path, cancellationToken);
    }

    /// <summary>Export the previously captured preset collection as a single exchange document; immediately fix the input without reading or modifying the personal library.</summary>
    public async Task ExportPresetsAsync(IEnumerable<VideoExportPreset> presets, string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presets);
        var exported = new VideoExportPresetCollection { Presets = presets.ToImmutableArray() };
        var destination = GetExportDestination(path);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await VideoExportPresetStore.SaveAsync(exported, destination, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>The host must wait for all asynchronous operations to complete before releasing resources. If the operations are not completed yet, the resource cannot be released to maintain its defined lifecycle.</summary>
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
                throw new InvalidOperationException("Wait for video export preset operations to finish before disposing of the library.");
            }

            disposed = true;
            gate.Dispose();
        }
    }

    private string GetExportDestination(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var destination = Path.GetFullPath(path);
        var resolvedDestination = ResolveParentDirectories(destination);
        var resolvedLibrary = ResolveParentDirectories(filePath);
        if (string.Equals(resolvedDestination, resolvedLibrary, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal))
        {
            throw new InvalidDataException("The export destination cannot overwrite the video export preset library in use.");
        }

        return destination;
    }

    private static string ResolveParentDirectories(string path)
    {
        var directory = ResolveDirectory(new(Path.GetDirectoryName(path)!));
        return Path.Combine(directory, Path.GetFileName(path));
    }

    private static string ResolveDirectory(DirectoryInfo directory)
    {
        if (directory.Parent is not { } parent)
        {
            return directory.FullName;
        }

        var resolved = new DirectoryInfo(Path.Combine(ResolveDirectory(parent), directory.Name));
        if (resolved.Exists && resolved.ResolveLinkTarget(true) is { } target)
        {
            return ResolveDirectory(new(target.FullName));
        }

        return resolved.FullName;
    }

    private async Task CommitAsync(VideoExportPresetCollection updated, CancellationToken cancellationToken)
    {
        await VideoExportPresetStore.SaveAsync(updated, filePath, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref snapshot, updated);
    }

    private Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        return loaded ? Task.CompletedTask : ReadAsync(cancellationToken);
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        VideoExportPresetCollection result;
        try
        {
            result = await VideoExportPresetStore.LoadAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            result = new();
        }
        catch (DirectoryNotFoundException)
        {
            result = new();
        }

        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref snapshot, result);
        loaded = true;
    }

    private int FindIndex(Guid id)
    {
        for (var index = 0; index < snapshot.Presets.Length; index++)
        {
            if (snapshot.Presets[index].Id == id)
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
        gate.Release();
        lock (lifetime)
        {
            operations--;
        }
    }
}
