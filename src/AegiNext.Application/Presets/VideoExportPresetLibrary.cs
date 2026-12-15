using System.Collections.Immutable;
using AegiNext.Application.Presets;

namespace AegiNext.Export.Presets;

/// <summary>Edits the host's ordered export presets or a standalone exchange file.</summary>
public sealed class VideoExportPresetLibrary : IDisposable
{
    private readonly EffectLibraryRepository? repository;
    private readonly string? filePath;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock lifetime = new();
    private VideoExportPresetCollection snapshot = new();
    private bool disposed;
    private bool loaded;
    private int operations;

    /// <summary>Use the shared resource repository without taking ownership of its lifetime.</summary>
    public VideoExportPresetLibrary(EffectLibraryRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        this.repository = repository;
    }

    /// <summary>Open an explicitly selected standalone preset file.</summary>
    public VideoExportPresetLibrary(string absoluteFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absoluteFilePath);
        if (!Path.IsPathFullyQualified(absoluteFilePath))
        {
            throw new ArgumentException("The video export preset library path must be an absolute local path.", nameof(absoluteFilePath));
        }

        filePath = Path.GetFullPath(absoluteFilePath);
    }

    public VideoExportPresetCollection Snapshot => repository?.Snapshot.ExportPresets ?? Volatile.Read(ref snapshot);

    /// <summary>Load the local library completely; if it does not exist, publish an empty library. Damaged files will be retained as the last successful snapshot.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await (repository?.LoadAsync(cancellationToken) ?? ReadAsync(cancellationToken)).ConfigureAwait(false);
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
            await UpdateAsync(current =>
            {
                var existing = current.Presets.FirstOrDefault(item => item.Id == preset.Id);
                var items = existing is null ? current.Presets.Add(preset) : current.Presets.Replace(existing, preset);
                return current with { Presets = items };
            }, cancellationToken).ConfigureAwait(false);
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

            await UpdateAsync(current =>
            {
                var items = current.Presets.RemoveAll(preset => selection.Contains(preset.Id));
                if (current.Presets.Length - items.Length != selection.Count)
                {
                    throw new InvalidDataException("The video export preset to delete does not exist.");
                }
                return current with { Presets = items };
            }, cancellationToken).ConfigureAwait(false);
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

            var incoming = new VideoExportPresetCollection();
            foreach (var path in inputs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var imported = await VideoExportPresetStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
                incoming = incoming with { Presets = incoming.Presets.AddRange(imported.Presets) };
                VideoExportPresetValidator.Validate(incoming);
            }

            if (!incoming.Presets.IsEmpty)
            {
                await UpdateAsync(current => current with { Presets = current.Presets.AddRange(incoming.Presets) },
                    cancellationToken).ConfigureAwait(false);
            }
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
            var exported = Snapshot;
            if (ids is not null)
            {
                var selection = ids.ToHashSet();
                var selected = exported.Presets.Where(preset => selection.Contains(preset.Id)).ToImmutableArray();
                if (selected.Length != selection.Count)
                {
                    throw new InvalidDataException("The video export preset to export does not exist.");
                }

                exported = exported with { Presets = selected };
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
        if (repository?.IsManagedPath(destination) == true ||
            filePath is not null && string.Equals(EffectLibraryPath.ResolvePhysicalPath(destination),
                EffectLibraryPath.ResolvePhysicalPath(filePath), OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal))
        {
            throw new InvalidDataException("The export destination cannot overwrite the video export preset library in use.");
        }

        return destination;
    }

    private async Task UpdateAsync(Func<VideoExportPresetCollection, VideoExportPresetCollection> update,
        CancellationToken cancellationToken)
    {
        if (repository is not null)
        {
            await repository.UpdateContentAsync(current => current with { ExportPresets = update(current.ExportPresets) },
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }
        await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
        var updated = update(snapshot);
        await VideoExportPresetStore.SaveAsync(updated, filePath!, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref snapshot, updated);
    }

    private Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        return repository?.EnsureInitializedAsync(cancellationToken) ?? (loaded ? Task.CompletedTask : ReadAsync(cancellationToken));
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        VideoExportPresetCollection result;
        try
        {
            result = await VideoExportPresetStore.LoadAsync(filePath!, cancellationToken).ConfigureAwait(false);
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
