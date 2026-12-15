using System.Collections.Immutable;

namespace AegiNext.Application.Presets;

/// <summary>Commit the individual script library in serial mode; only publish immutable snapshots after atomic writes are successful.</summary>
public sealed class EffectScriptPresetLibrary : IDisposable
{
    private readonly string filePath;
    private readonly EffectLibraryRepository? repository;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock lifetime = new();
    private EffectScriptPresetDocument snapshot = new();
    private bool loaded;
    private bool disposed;
    private int operations;

    /// <summary>The absolute file path within the personal data directory is provided by the compose.</summary>
    public EffectScriptPresetLibrary(string absoluteFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absoluteFilePath);
        if (!Path.IsPathFullyQualified(absoluteFilePath))
        {
            throw new ArgumentException("The path to the effect script library must be an absolute path.", nameof(absoluteFilePath));
        }

        filePath = Path.GetFullPath(absoluteFilePath);
    }

    /// <summary>Connects to the shared multi-file libraries owned by the host; the backend manages only its own operation lifecycle.</summary>
    public EffectScriptPresetLibrary(EffectLibraryRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        this.repository = repository;
        filePath = repository.ManifestPath;
    }

    public EffectScriptPresetDocument Snapshot => repository?.Snapshot.Effects ?? Volatile.Read(ref snapshot);

    /// <summary>Load and verify the entire library; use an empty library if it does not exist, and retain the last successful snapshot in case of corruption.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async () =>
        {
            if (repository is not null)
            {
                await repository.LoadAsync(cancellationToken).ConfigureAwait(false);
                loaded = true;
            }
            else
            {
                await ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);
    }

    /// <summary>When adding or modifying personal templates, any conflicts will be rejected before they are saved to the disk.</summary>
    public Task UpsertAsync(EffectScriptPreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return ExecuteAsync(async () =>
        {
            if (repository is not null)
            {
                await repository.UpdateEffectsAsync(current =>
                {
                    var index = FindIndex(current, preset.Id);
                    var items = index < 0 ? current.Presets.Add(preset) : current.Presets.SetItem(index, preset);
                    return current with { Presets = items };
                }, cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var index = FindIndex(preset.Id);
            var items = index < 0 ? snapshot.Presets.Add(preset) : snapshot.Presets.SetItem(index, preset);
            await CommitAsync(snapshot with { Presets = items }, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Delete the personal template. If it fails, keep the snapshot and disk content.</summary>
    public Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return RemoveAsync([id], cancellationToken);
    }

    /// <summary>Fix and deduplicate all identities; commit the changes after complete verification. If there is a failure or cancellation, do not delete only some of the data.</summary>
    public Task RemoveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selection = ids.ToHashSet();
        return ExecuteAsync(async () =>
        {
            if (selection.Count == 0)
            {
                return;
            }

            if (repository is not null)
            {
                await repository.UpdateEffectsAsync(current =>
                {
                    if (current.Presets.Count(preset => selection.Contains(preset.Id)) != selection.Count)
                    {
                        throw new InvalidDataException("The effect template does not exist.");
                    }
                    return current with { Presets = current.Presets.Where(preset => !selection.Contains(preset.Id)).ToImmutableArray() };
                }, cancellationToken: cancellationToken).ConfigureAwait(false);
                return;
            }

            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot.Presets.Count(preset => selection.Contains(preset.Id)) != selection.Count)
            {
                throw new InvalidDataException("The effect template does not exist.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var items = snapshot.Presets.Where(preset => !selection.Contains(preset.Id)).ToImmutableArray();
            await CommitAsync(snapshot with { Presets = items }, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>The atom is imported as a single .aegifx; the name uses a script identifier, resulting in a clear conflict resolution.</summary>
    public Task ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        return ImportAsync([path], cancellationToken);
    }

    /// <summary>Read all scripts and verify the merged collection before committing it once. Failures, conflicts, or cancellations will not result in partial storage of the data.</summary>
    public Task ImportAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        return ImportAsync(paths, null, cancellationToken);
    }

    /// <summary>Reads and validates all scripts before invoking the commit boundary for the library replacement.</summary>
    public Task ImportAsync(IEnumerable<string> paths, Action? beforeCommit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var inputs = paths.ToArray();
        return ExecuteAsync(async () =>
        {
            if (inputs.Length == 0)
            {
                return;
            }

            if (repository is not null)
            {
                var imported = ImmutableArray.CreateBuilder<EffectScriptPreset>();
                foreach (var path in inputs)
                {
                    if (string.Equals(Path.GetExtension(path), ".aegieffect", StringComparison.OrdinalIgnoreCase))
                    {
                        imported.Add(await EffectScriptPresetStore.ReadPresetAsync(path, cancellationToken).ConfigureAwait(false));
                    }
                    else
                    {
                        var template = await EffectScriptPresetStore.ReadScriptAsync(path, cancellationToken).ConfigureAwait(false);
                        imported.Add(new(Guid.NewGuid(), template.Script.Id, template.Source));
                    }
                }
                await repository.UpdateEffectsAsync(current => current with { Presets = current.Presets.AddRange(imported) },
                    beforeCommit, cancellationToken).ConfigureAwait(false);
                return;
            }

            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var items = snapshot.Presets;
            foreach (var path in inputs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var template = await EffectScriptPresetStore.ReadScriptAsync(path, cancellationToken).ConfigureAwait(false);
                items = items.Add(new(Guid.NewGuid(), template.Script.Id, template.Source));
            }

            var combined = snapshot with { Presets = items };
            EffectScriptPresetService.Validate(combined);
            cancellationToken.ThrowIfCancellationRequested();
            await CommitAsync(combined, beforeCommit, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Export the source file using the personal template. Overwriting the current personal library is not allowed.</summary>
    public Task ExportAsync(Guid id, string path, CancellationToken cancellationToken = default)
    {
        if (repository?.IsManagedPath(path) == true || string.Equals(Path.GetFullPath(path), filePath,
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidDataException("The export position cannot be the current effect script library.");
        }

        return ExecuteAsync(async () =>
        {
            await EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);
            var preset = Snapshot.Presets.FirstOrDefault(item => item.Id == id) ?? throw new InvalidDataException("The effect template does not exist.");
            await EffectScriptPresetStore.WriteScriptAsync(preset.Source, path, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Export the original snapshot of the selected built-in or personal template. The library will not be changed, and it is not allowed to overwrite the current library files.</summary>
    public Task ExportAsync(EffectScriptPreset preset, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var destination = Path.GetFullPath(path);
        if (repository?.IsManagedPath(destination) == true || string.Equals(destination, filePath,
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidDataException("The export position cannot be the current effect script library.");
        }

        return ExecuteAsync(() => EffectScriptPresetStore.WriteScriptAsync(preset.Source, destination, cancellationToken), cancellationToken);
    }

    /// <summary>The host must wait for the current operations to complete before proceeding. If the host attempts to use the system after releasing it, the request will be rejected.</summary>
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
                throw new InvalidOperationException("Please wait for the effect script library to complete its asynchronous operations.");
            }

            disposed = true;
            gate.Dispose();
        }
    }

    private async Task ExecuteAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            operations++;
        }

        var acquired = false;
        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            await action().ConfigureAwait(false);
        }
        finally
        {
            if (acquired)
            {
                gate.Release();
            }

            lock (lifetime)
            {
                operations--;
            }
        }
    }

    private Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        return loaded ? Task.CompletedTask : ReadAsync(cancellationToken);
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        if (repository is not null)
        {
            await repository.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            loaded = true;
            return;
        }
        EffectScriptPresetDocument value;
        try
        {
            value = await EffectScriptPresetStore.LoadAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            value = new();
        }
        catch (DirectoryNotFoundException)
        {
            value = new();
        }

        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref snapshot, value);
        loaded = true;
    }

    private Task CommitAsync(EffectScriptPresetDocument value, CancellationToken cancellationToken)
    {
        return CommitAsync(value, null, cancellationToken);
    }

    private async Task CommitAsync(EffectScriptPresetDocument value, Action? beforeCommit, CancellationToken cancellationToken)
    {
        await EffectScriptPresetStore.SaveAsync(value, filePath, beforeCommit, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref snapshot, value);
    }

    private int FindIndex(Guid id)
    {
        return FindIndex(snapshot, id);
    }

    private static int FindIndex(EffectScriptPresetDocument collection, Guid id)
    {
        for (var index = 0; index < collection.Presets.Length; index++)
        {
            if (collection.Presets[index].Id == id)
            {
                return index;
            }
        }

        return -1;
    }
}
