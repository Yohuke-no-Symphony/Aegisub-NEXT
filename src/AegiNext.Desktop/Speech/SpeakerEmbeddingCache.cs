using System.Diagnostics;
using System.Security;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerEmbeddingCache : IAsyncDisposable
{
    private const string EXTENSION = ".aemb";
    private readonly string[] directories;
    private readonly EffectLibraryRepository? library;
    private readonly Lock maintenanceGate = new();
    private Task maintenance = Task.CompletedTask;
    private bool disposed;

    internal SpeakerEmbeddingCache(string userDataRoot, EffectLibraryRepository? library = null)
    {
        directories = CacheDirectories(userDataRoot);
        this.library = library;
        if (library is not null)
        {
            library.Changed += OnLibraryChanged;
        }
    }

    private string DirectoryPath => directories[^1];

    internal static string GetDirectoryPath(string userDataRoot) => CacheDirectories(userDataRoot)[^1];

    private static string[] CacheDirectories(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var caches = Path.Combine(root, "caches");
        var embeddings = Path.Combine(caches, "speaker-embeddings");
        return [root, caches, embeddings, Path.Combine(embeddings, "v1")];
    }

    internal static bool IsCacheFileName(string name) =>
        name.EndsWith(EXTENSION, StringComparison.Ordinal) && SpeakerEmbeddingCacheEntry.IsDigest(name.AsSpan(..^EXTENSION.Length));

    internal Task<SpeakerEmbeddingCacheBatch> ReadAsync(string modelId, string modelSha256,
        IEnumerable<string> sampleHashes, CancellationToken token) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        var dimension = SpeakerModelCatalog.EmbeddingDimension(modelId);
        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(modelId) && SpeakerEmbeddingCacheEntry.IsDigest(modelSha256))
        {
            var model = new SpeakerVoiceModelCompatibility(modelId, modelSha256.ToLowerInvariant(), dimension);
            foreach (var sample in sampleHashes)
            {
                token.ThrowIfCancellationRequested();
                if (SpeakerEmbeddingCacheEntry.IsDigest(sample) && !keys.ContainsKey(sample))
                {
                    keys.Add(sample, SpeakerEmbeddingCacheEntry.Key(sample, model));
                }
            }
        }
        if (keys.Count == 0)
        {
            return new SpeakerEmbeddingCacheBatch(Guid.Empty, dimension, keys);
        }
        Guid generation;
        try
        {
            RequireDirectories(create: true);
            using var lease = await SpeakerEmbeddingCacheLease.AcquireAsync(DirectoryPath, token).ConfigureAwait(false);
            if (lease.Generation == Guid.Empty)
            {
                lease.Invalidate();
            }
            generation = lease.Generation;
        }
        catch (Exception error) when (IsFileError(error))
        {
            return new SpeakerEmbeddingCacheBatch(Guid.Empty, dimension, keys);
        }
        var batch = new SpeakerEmbeddingCacheBatch(generation, dimension, keys);
        foreach (var (sample, key) in keys)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(Path.Combine(DirectoryPath, key + EXTENSION));
                if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }
                using var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (SpeakerEmbeddingCacheEntry.Decode(input, sample, key, dimension) is { } vector)
                {
                    batch.Hits.Add(sample, vector);
                }
            }
            catch (Exception error) when (IsFileError(error) || error is OverflowException)
            {
                Trace.TraceWarning("Cannot read a speaker embedding cache entry: {0}", error.GetType().Name);
            }
        }
        return batch;
    }, token);

    internal Task WriteAsync(SpeakerEmbeddingCacheBatch batch, IReadOnlyDictionary<string, float[]> vectors,
        CancellationToken token) => Task.Run(async () =>
    {
        if (batch.Generation == Guid.Empty || vectors.Count == 0)
        {
            return;
        }
        var current = library is null ? null : Samples(library.Snapshot).ToHashSet(StringComparer.Ordinal);
        foreach (var (sample, vector) in vectors)
        {
            token.ThrowIfCancellationRequested();
            if (!batch.Keys.TryGetValue(sample, out var key) || current?.Contains(sample) == false ||
                SpeakerEmbeddingCacheEntry.Encode(sample, key, batch.Dimension, vector) is not { } bytes)
            {
                continue;
            }

            try
            {
                RequireDirectories(create: false);
                using var lease = await SpeakerEmbeddingCacheLease.AcquireAsync(DirectoryPath, token).ConfigureAwait(false);
                if (batch.Generation != lease.Generation)
                {
                    return;
                }
                var path = Path.Combine(DirectoryPath, key + EXTENSION);
                if (new FileInfo(path).LinkTarget is null)
                {
                    await McpSettingsFile.WritePrivateFileAsync(path, bytes, token).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (IsFileError(error))
            {
                Trace.TraceWarning("Cannot update the speaker embedding cache: {0}", error.GetType().Name);
                return;
            }
        }
    }, token);

    internal Task<(long DeletedBytes, int FailedCount)> ClearDiskAsync(string userDataRoot, Action enterCommit,
        CancellationToken token)
    {
        if (DirectoryPath != GetDirectoryPath(userDataRoot))
        {
            throw new InvalidOperationException("The speaker embedding cache belongs to another user directory.");
        }
        return Task.Run(() => RemoveAsync(null, enterCommit, token), token);
    }

    private async Task<(long DeletedBytes, int FailedCount)> RemoveAsync(HashSet<string>? removed,
        Action? enterCommit, CancellationToken token)
    {
        try
        {
            RequireDirectories(create: false);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (0, 0);
        }
        using var lease = await SpeakerEmbeddingCacheLease.AcquireAsync(DirectoryPath, token).ConfigureAwait(false);
        var candidates = new List<FileInfo>();
        foreach (var file in new DirectoryInfo(DirectoryPath).EnumerateFiles())
        {
            token.ThrowIfCancellationRequested();
            if (IsCacheFileName(file.Name) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                candidates.Add(file);
            }
        }
        token.ThrowIfCancellationRequested();
        if (candidates.Count > 0 || lease.Generation != Guid.Empty)
        {
            enterCommit?.Invoke();
        }
        if (lease.Generation != Guid.Empty)
        {
            lease.Invalidate();
        }
        long deleted = 0;
        var failed = 0;
        foreach (var file in candidates)
        {
            try
            {
                RequireDirectories(create: false);
                if ((File.GetAttributes(file.FullName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                {
                    failed++;
                    continue;
                }
                file.Refresh();
                if (removed is not null)
                {
                    using var input = file.OpenRead();
                    if (SpeakerEmbeddingCacheEntry.ReadSample(input) is not { } sample || !removed.Contains(sample))
                    {
                        continue;
                    }
                }
                var size = file.Length;
                file.Delete();
                deleted += size;
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }
            catch (Exception error) when (IsFileError(error))
            {
                failed++;
            }
        }
        return (deleted, failed);
    }

    private void OnLibraryChanged(object? sender, EffectLibraryChangedEventArgs args)
    {
        if (args.Previous.Voices == args.Current.Voices || args.Previous.Voices.IsEmpty)
        {
            return;
        }
        var removed = Samples(args.Previous).Except(Samples(args.Current), StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (removed.Count == 0)
        {
            return;
        }
        lock (maintenanceGate)
        {
            if (disposed)
            {
                return;
            }
            var previous = maintenance;
            maintenance = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                removed.ExceptWith(Samples(library!.Snapshot));
                if (removed.Count == 0)
                {
                    return;
                }
                try
                {
                    await RemoveAsync(removed, null, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception error) when (IsFileError(error))
                {
                    Trace.TraceWarning("Cannot remove unused speaker embeddings: {0}", error.GetType().Name);
                }
            });
        }
    }

    private static IEnumerable<string> Samples(EffectLibrarySnapshot snapshot) =>
        snapshot.Voices.SelectMany(voice => voice.Samples).Select(sample => sample.Sha256);

    private void RequireDirectories(bool create)
    {
        foreach (var path in directories)
        {
            if (create && !OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            else if (create)
            {
                Directory.CreateDirectory(path);
            }
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            {
                throw new IOException("The speaker embedding cache path must contain only regular directories.");
            }
        }
    }

    private static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException or SecurityException;

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (maintenanceGate)
        {
            disposed = true;
            if (library is not null)
            {
                library.Changed -= OnLibraryChanged;
            }
            return new(maintenance);
        }
    }
}
