using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.Settings.UserData;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerEmbeddingCacheTests
{
    private static readonly string sample = new('a', 64);
    private static readonly string second = new('b', 64);
    private static readonly string weights = new('d', 64);
    private const string MODEL = "test-extractor";

    [Fact]
    public async Task ReopeningReusesOnlyMatchingSamplesAndWeightsBitForBit()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var vector = new[] { 0.6f, -0.8f };
        await using (var cache = new SpeakerEmbeddingCache(root.Path))
        {
            var batch = await cache.ReadAsync(MODEL, weights, [sample, sample], default);
            Assert.Empty(batch.Hits);
            Assert.Single(batch.Keys);
            await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = vector, [second] = vector }, default);
        }

        await using var reopened = new SpeakerEmbeddingCache(root.Path);
        var warm = await reopened.ReadAsync(MODEL, weights, [sample, second], default);
        var hit = Assert.Single(warm.Hits);
        Assert.Equal(vector, hit.Value);
        Assert.Equal(sample, hit.Key);
        Assert.Empty((await reopened.ReadAsync(MODEL, second, [sample], default)).Hits);
        Assert.Empty((await reopened.ReadAsync("other", weights, [sample], default)).Hits);

        var path = Assert.Single(Directory.GetFiles(SpeakerEmbeddingCache.GetDirectoryPath(root.Path), "*.aemb"));
        Assert.Equal(warm.Keys[sample] + ".aemb", Path.GetFileName(path));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.GetDirectoryName(path)!));
        }
    }

    [Fact]
    public void TheProcessingContractIsPartOfEachCacheKey()
    {
        var model = new SpeakerVoiceModelCompatibility(MODEL, weights, 3);
        var key = SpeakerEmbeddingCacheEntry.Key(sample, model);
        Assert.NotEqual(key, SpeakerEmbeddingCacheEntry.Key(sample, model with { AlgorithmVersion = 2 }));
        Assert.NotEqual(key, SpeakerEmbeddingCacheEntry.Key(sample, model with { PreprocessingVersion = 2 }));
        Assert.NotEqual(key, SpeakerEmbeddingCacheEntry.Key(sample, model with { NormalizationVersion = 2 }));
        Assert.NotEqual(key, SpeakerEmbeddingCacheEntry.Key(sample, model with { ExtractionVersion = 2 }));
        Assert.NotEqual(key, SpeakerEmbeddingCacheEntry.Key(sample, model with { Dimension = 4 }));
    }

    [Fact]
    public async Task BadChecksumsWrongDimensionsAndUnusableVectorsAreMissesAndCanBeRebuilt()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        Task<SpeakerEmbeddingCacheBatch> Read() => cache.ReadAsync("campplus-zh-en", weights, [sample], default);
        var batch = await Read();
        Assert.Equal(192, batch.Dimension);
        var valid = new float[batch.Dimension];
        valid[0] = 1;
        var path = Path.Combine(SpeakerEmbeddingCache.GetDirectoryPath(root.Path), batch.Keys[sample] + ".aemb");
        foreach (var bad in new[] { new[] { 1f, 0f }, new float[batch.Dimension], Enumerable.Repeat(float.NaN, batch.Dimension).ToArray() })
        {
            await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = bad }, default);
            Assert.False(File.Exists(path));
        }

        var wrong = SpeakerEmbeddingCacheEntry.Encode(sample, batch.Keys[sample], 2, [1f, 0f]);
        await File.WriteAllBytesAsync(path, wrong!);
        Assert.Empty((await Read()).Hits);
        await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = valid }, default);
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[^1] ^= 0x80;
        await File.WriteAllBytesAsync(path, bytes);
        Assert.Empty((await Read()).Hits);
        await File.WriteAllBytesAsync(path, [1, 2]);
        Assert.Empty((await Read()).Hits);
        await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = valid }, default);
        Assert.Equal(valid, (await Read()).Hits[sample]);
    }

    [Fact]
    public async Task ClearInvalidatesOutstandingBatchesAcrossInstancesWithoutDeletingOtherFiles()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var writer = new SpeakerEmbeddingCache(root.Path);
        await using var cleaner = new SpeakerEmbeddingCache(root.Path);
        var batch = await writer.ReadAsync(MODEL, weights, [sample], default);
        var vectors = new Dictionary<string, float[]> { [sample] = [1, 0] };
        await Task.WhenAll(writer.WriteAsync(batch, vectors, default), cleaner.WriteAsync(batch, vectors, default));
        var directory = SpeakerEmbeddingCache.GetDirectoryPath(root.Path);
        var item = Assert.Single(Directory.EnumerateFiles(directory, "*.aemb"));
        var length = new FileInfo(item).Length;
        var nested = Directory.CreateDirectory(Path.Combine(directory, "nested"));
        var unknown = new[] { Path.Combine(directory, "notes.aemb"), item + ".tmp", Path.Combine(nested.FullName, Path.GetFileName(item)) };
        foreach (var path in unknown)
        {
            await File.WriteAllTextAsync(path, "keep");
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cleaner.ClearDiskAsync(root.Path,
            () => throw new OperationCanceledException(), default));
        Assert.True(File.Exists(item));
        var commits = 0;
        Assert.Equal((length, 0), await cleaner.ClearDiskAsync(root.Path, () => commits++, default));
        Assert.Equal(1, commits);
        await writer.WriteAsync(batch, vectors, default);
        Assert.False(File.Exists(item));
        foreach (var path in unknown)
        {
            Assert.Equal("keep", await File.ReadAllTextAsync(path));
        }
        var fresh = await writer.ReadAsync(MODEL, weights, [sample], default);
        Assert.NotEqual(batch.Generation, fresh.Generation);
        await writer.WriteAsync(fresh, vectors, default);
        Assert.True(File.Exists(item));
    }

    [Fact]
    public async Task ClearingAnEmptyCacheStillPreventsAnEarlierAnalysisFromRepopulatingIt()
    {
        using var root = new TemporaryWorkbenchDirectory();
        using var other = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var batch = await cache.ReadAsync(MODEL, weights, [sample], default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ClearDiskAsync(other.Path, () => Assert.Fail(), default));
        Assert.Empty(Directory.GetFileSystemEntries(other.Path));
        Assert.Equal((0L, 0), await cache.ClearDiskAsync(root.Path, () => { }, default));
        await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = [1, 0] }, default);
        Assert.Empty((await cache.ReadAsync(MODEL, weights, [sample], default)).Hits);
    }

    [Fact]
    public async Task InterruptedGenerationUpdateRejectsOldWritesAndRecoversForNewJobs()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var previous = await cache.ReadAsync(MODEL, weights, [sample], default);
        var folder = SpeakerEmbeddingCache.GetDirectoryPath(root.Path);
        await File.WriteAllBytesAsync(Path.Combine(folder, ".generation"), [1, 2]);
        var vectors = new Dictionary<string, float[]> { [sample] = [1, 0] };
        await cache.WriteAsync(previous, vectors, default);
        var current = await cache.ReadAsync(MODEL, weights, [sample], default);
        Assert.Empty(current.Hits);
        Assert.NotEqual(previous.Generation, current.Generation);
        await cache.WriteAsync(current, vectors, default);
        Assert.Single((await cache.ReadAsync(MODEL, weights, [sample], default)).Hits);
    }

    [Fact]
    public async Task AnUnwritableCacheAfterInferenceDoesNotLoseTheComputedVectorsOrTruncateFiles()
    {
        using var root = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var batch = await cache.ReadAsync(MODEL, weights, [sample], default);
        var folder = SpeakerEmbeddingCache.GetDirectoryPath(root.Path);
        var path = Path.Combine(folder, batch.Keys[sample] + ".aemb");
        Directory.CreateDirectory(path);
        var vectors = new Dictionary<string, float[]> { [sample] = [1, 0] };
        await cache.WriteAsync(batch, vectors, default);
        Assert.Equal(new[] { 1f, 0f }, vectors[sample]);
        Assert.True(Directory.Exists(path));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        Assert.Empty((await cache.ReadAsync(MODEL, weights, [sample], default)).Hits);
    }

    [Fact]
    public async Task LinkedEntriesAndLeaseAreNeverReadOverwrittenOrDeleted()
    {
        using var root = new TemporaryWorkbenchDirectory();
        using var outside = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var batch = await cache.ReadAsync(MODEL, weights, [sample], default);
        var folder = SpeakerEmbeddingCache.GetDirectoryPath(root.Path);
        var path = Path.Combine(folder, batch.Keys[sample] + ".aemb");
        var original = SpeakerEmbeddingCacheEntry.Encode(sample, batch.Keys[sample], 2, [1, 0])!;
        var external = Path.Combine(outside.Path, "test.aemb");
        await File.WriteAllBytesAsync(external, original);
        try
        {
            File.CreateSymbolicLink(path, external);
        }
        catch (Exception error) when (OperatingSystem.IsWindows() && error is IOException or UnauthorizedAccessException)
        {
            return;
        }
        Assert.Empty((await cache.ReadAsync(MODEL, weights, [sample], default)).Hits);
        await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = [0, 1] }, default);
        Assert.Equal(0, UserDataUsageScanner.Scan(root.Path, default).SpeakerEmbeddings.Count);
        Assert.Equal((0L, 0), await cache.ClearDiskAsync(root.Path, () => { }, default));
        Assert.NotNull(new FileInfo(path).LinkTarget);

        var lease = Path.Combine(folder, ".generation");
        File.Delete(lease);
        File.CreateSymbolicLink(lease, external);
        Assert.Equal(Guid.Empty, (await cache.ReadAsync(MODEL, weights, [sample], default)).Generation);
        await Assert.ThrowsAsync<IOException>(() => cache.ClearDiskAsync(root.Path, () => Assert.Fail(), default));
        Assert.Equal(original, await File.ReadAllBytesAsync(external));
    }

    [Fact]
    public async Task ABlockedCacheDirectoryDoesNotAbortAnalysisOrFollowLinks()
    {
        using var outside = new TemporaryWorkbenchDirectory();
        using var root = new TemporaryWorkbenchDirectory();
        await using var cache = new SpeakerEmbeddingCache(root.Path);
        var path = Path.Combine(root.Path, "caches");
        if (OperatingSystem.IsWindows())
        {
            await File.WriteAllTextAsync(path, "not a directory");
        }
        else
        {
            Directory.CreateSymbolicLink(path, outside.Path);
        }
        var batch = await cache.ReadAsync(MODEL, weights, [sample], default);
        Assert.Empty(batch.Hits);
        await cache.WriteAsync(batch, new Dictionary<string, float[]> { [sample] = [1, 0] }, default);
        Assert.Empty(Directory.GetFileSystemEntries(outside.Path));
        await Assert.ThrowsAsync<IOException>(() => cache.ClearDiskAsync(root.Path, () => Assert.Fail(), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.ReadAsync(MODEL, weights, [sample], new(true)));
    }

    [Fact]
    public async Task OnlyTheLastSampleRemovalPrunesItsVectorsForAllExtractors()
    {
        using var root = new TemporaryWorkbenchDirectory();
        using var library = new EffectLibraryRepository(Path.Combine(root.Path, "effect-library"));
        await library.LoadAsync();
        var recording = Path.Combine(root.Path, "reference.wav");
        SpeakerWaveFile.Write(recording, new float[4 * SpeakerWaveFile.SAMPLE_RATE]);
        var firstRole = await library.RegisterVoiceSampleAsync(new() { Name = "A" }, recording);
        var secondRole = await library.RegisterVoiceSampleAsync(new() { Name = "B" }, recording);
        var hash = library.Snapshot.Voices[0].Samples[0].Sha256;
        var vectors = new Dictionary<string, float[]> { [hash] = [1, 0] };
        await using (var cache = new SpeakerEmbeddingCache(root.Path, library))
        {
            foreach (var model in new[] { MODEL, "other" })
            {
                var batch = await cache.ReadAsync(model, weights, [hash], default);
                await cache.WriteAsync(batch, vectors, default);
            }
            await library.RemoveVoiceSampleAsync(firstRole.Id, hash);
            await library.RenameVoiceAsync(secondRole.Id, "B2");
        }
        var retained = UserDataUsageScanner.Scan(root.Path, default);
        Assert.Equal(2, retained.SpeakerEmbeddings.Count);
        await using (var cache = new SpeakerEmbeddingCache(root.Path, library))
        {
            var old = await cache.ReadAsync(MODEL, weights, [hash], default);
            Assert.Single(old.Hits);
            await library.RemoveVoiceAsync(secondRole.Id);
            await cache.WriteAsync(old, vectors, default);
        }
        Assert.Equal(0, UserDataUsageScanner.Scan(root.Path, default).SpeakerEmbeddings.Count);
        Assert.True(File.Exists(recording));
    }
}
