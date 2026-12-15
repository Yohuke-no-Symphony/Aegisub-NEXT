using System.Text.Json;
using AegiNext.Application.Tasks;
using System.Text.Json.Serialization;
using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;
using AegiNext.Desktop.Workspace;

namespace AegiNext.Desktop.Startup;

internal sealed class RecentProjectService : IAsyncDisposable
{
    private const int MAX_RECENT_ENTRIES = 20;
    private const int MAX_FILE_BYTES = 65536;
    private static readonly StringComparer pathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;
    private static readonly JsonSerializerOptions jsonOptions = new()
    {
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private readonly string storagePath;
    private readonly Lock stateGate = new();
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private ReadOnlyCollection<RecentProjectEntry> entries = Array.AsReadOnly<RecentProjectEntry>([]);
    private readonly List<Func<ReadOnlyCollection<RecentProjectEntry>, ReadOnlyCollection<RecentProjectEntry>>> pending = [];
    private readonly AegiTaskService tasks;
    private readonly bool ownsTasks;
    private Task? disposeTask;
    private bool disposing;

    internal RecentProjectService(string directory, AegiTaskService? tasks = null, bool deferLoad = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        storagePath = Path.Combine(Path.GetFullPath(directory), "recent-projects.json");
        ownsTasks = tasks is null;
        this.tasks = tasks ?? new();
        if (!deferLoad)
        {
            Load();
        }
    }

    internal event EventHandler? Changed;
    internal event EventHandler? ErrorChanged;
    internal Exception? LastError { get; private set; }

    internal IReadOnlyList<RecentProjectEntry> Entries
    {
        get
        {
            lock (stateGate)
            {
                return entries;
            }
        }
    }

    internal AegiTaskResource Resource => AegiTaskResource.DeferredStoragePath(storagePath);
    internal Task Completion => tasks.DrainAsync();

    internal Task InitializeAsync()
    {
        return Task.Run(Load);
    }

    internal void RefreshFromStorage()
    {
        try
        {
            bool changed;
            lock (stateGate)
            {
                if (disposing || pending.Count != 0)
                {
                    return;
                }
                var latest = ReadStorage();
                changed = !entries.SequenceEqual(latest);
                entries = latest;
            }
            SetError(null);
            if (changed)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                                      or ArgumentException or NotSupportedException)
        {
            SetError(error);
        }
    }

    private Task QueueWrite()
    {
        if (AegiTaskExecutionContext.Current is { } parent)
        {
            return parent.RunStageAsync("Tasks.RecentProjectsSave", _ => PersistAsync(), [Resource]);
        }
        return ObserveWriteAsync(tasks.Submit(new RecentProjectsWriteTask(this)).Completion);
    }

    private static async Task ObserveWriteAsync(Task pending)
    {
        await pending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    internal Task RecordAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var usedAt = DateTimeOffset.UtcNow;
        return ChangeAsync(current =>
        {
            var existing = current.FirstOrDefault(entry => pathComparer.Equals(entry.Path, fullPath));
            var value = new RecentProjectEntry(fullPath, Path.GetFileNameWithoutExtension(fullPath),
                usedAt, existing?.IsPinned ?? false);
            return NormalizeEntries(current.Where(entry => !pathComparer.Equals(entry.Path, fullPath)).Prepend(value));
        });
    }

    internal Task SetPinnedAsync(string path, bool isPinned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        return ChangeAsync(current =>
        {
            var existing = current.FirstOrDefault(entry => pathComparer.Equals(entry.Path, fullPath));
            if (existing is null || existing.IsPinned == isPinned)
            {
                return current;
            }
            return NormalizeEntries(current.Select(entry => pathComparer.Equals(entry.Path, fullPath)
                ? entry with { IsPinned = isPinned }
                : entry));
        });
    }

    internal Task RemoveAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        return ChangeAsync(current =>
        {
            var remaining = current.Where(entry => !pathComparer.Equals(entry.Path, fullPath)).ToArray();
            return remaining.Length == current.Count ? current : Array.AsReadOnly(remaining);
        });
    }

    private Task ChangeAsync(Func<ReadOnlyCollection<RecentProjectEntry>, ReadOnlyCollection<RecentProjectEntry>> apply)
    {
        lock (stateGate)
        {
            ObjectDisposedException.ThrowIf(disposing, this);
            var updated = apply(entries);
            if (ReferenceEquals(entries, updated))
            {
                return Task.CompletedTask;
            }

            entries = updated;
            pending.Add(apply);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return QueueWrite();
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (stateGate)
        {
            disposing = true;
            disposeTask ??= DisposeCoreAsync();
            return new(disposeTask);
        }
    }

    private void Load()
    {
        try
        {
            var loaded = ReadStorage();
            lock (stateGate)
            {
                entries = loaded;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                                          or ArgumentException or NotSupportedException)
        {
            LastError = error;
        }
    }

    private ReadOnlyCollection<RecentProjectEntry> ReadStorage()
    {
        if (!File.Exists(storagePath) && !Directory.Exists(storagePath))
        {
            return Array.AsReadOnly<RecentProjectEntry>([]);
        }

        if (new FileInfo(storagePath).Length > MAX_FILE_BYTES)
        {
            throw new InvalidDataException("The recent projects file is too large.");
        }

        var loaded = JsonSerializer.Deserialize<RecentProjectEntry[]>(File.ReadAllBytes(storagePath), jsonOptions)
                     ?? throw new InvalidDataException("The recent project records are empty.");
        var normalized = new List<RecentProjectEntry>(loaded.Length);
        foreach (var entry in loaded)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Path) ||
                string.IsNullOrWhiteSpace(entry.Name) || entry.LastUsedUtc == default)
            {
                throw new InvalidDataException("Recent project records are invalid.");
            }

            var fullPath = Path.GetFullPath(entry.Path);
            normalized.Add(new(fullPath, Path.GetFileNameWithoutExtension(fullPath),
                entry.LastUsedUtc.ToUniversalTime(), entry.IsPinned));
        }
        return NormalizeEntries(normalized);
    }

    private static ReadOnlyCollection<RecentProjectEntry> NormalizeEntries(IEnumerable<RecentProjectEntry> values)
    {
        var ordered = values.OrderByDescending(entry => entry.LastUsedUtc)
            .DistinctBy(entry => entry.Path, pathComparer).ToArray();
        return Array.AsReadOnly(ordered.Where(entry => entry.IsPinned)
            .Concat(ordered.Where(entry => !entry.IsPinned).Take(MAX_RECENT_ENTRIES)).ToArray());
    }

    internal async Task PersistAsync()
    {
        await writeGate.WaitAsync();
        Exception? failure = null;
        var changed = false;
        var temporary = storagePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Func<ReadOnlyCollection<RecentProjectEntry>, ReadOnlyCollection<RecentProjectEntry>>[] batch;
            lock (stateGate)
            {
                batch = [.. pending];
            }
            if (batch.Length == 0)
            {
                return;
            }
            try
            {
                using var storageLease = await AcquireStorageLeaseAsync();
                var latest = batch.Aggregate(ReadStorageForWrite(), (current, apply) => apply(current));
                var bytes = JsonSerializer.SerializeToUtf8Bytes(latest, jsonOptions);
                if (bytes.Length > MAX_FILE_BYTES)
                {
                    throw new InvalidDataException("The recent projects file is too large.");
                }

                await File.WriteAllBytesAsync(temporary, bytes);
                File.Move(temporary, storagePath, true);
                lock (stateGate)
                {
                    pending.RemoveRange(0, batch.Length);
                    var updated = pending.Aggregate(latest, (current, apply) => apply(current));
                    changed = !entries.SequenceEqual(updated);
                    entries = updated;
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException
                                          or ArgumentException or NotSupportedException)
        {
            failure = error;
        }
        finally
        {
            writeGate.Release();
        }

        SetError(failure);
        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private ReadOnlyCollection<RecentProjectEntry> ReadStorageForWrite()
    {
        try
        {
            return ReadStorage();
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or ArgumentException)
        {
            return Array.AsReadOnly<RecentProjectEntry>([]);
        }
    }

    private async Task<ProjectFileLease> AcquireStorageLeaseAsync()
    {
        var directory = Path.GetDirectoryName(storagePath)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            while (true)
            {
                if (ProjectFileLease.TryAcquire(directory, storagePath) is { } lease)
                {
                    return lease;
                }
                await Task.Delay(25, timeout.Token);
            }
        }
        catch (OperationCanceledException)
        {
            throw new IOException("Another application instance is updating the recent projects file.");
        }
    }

    private void SetError(Exception? error)
    {
        if (ReferenceEquals(LastError, error))
        {
            return;
        }

        LastError = error;
        ErrorChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task DisposeCoreAsync()
    {
        if (ownsTasks)
        {
            await tasks.DisposeAsync();
        }
        writeGate.Dispose();
    }
}
