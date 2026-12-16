using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Rendering;
using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.Tests;

/// <summary>Verify the real disk reuse, concurrency, and lifecycle boundaries of the font name cache.</summary>
public sealed class FontNamePreviewCacheTests
{
    /// <summary>Clearing only removes generated files. Existing memory previews survive and a cold cache regenerates them.</summary>
    [Fact]
    public async Task ClearDiskPreservesUnknownFilesAndMemoryPreviews()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var path = FontNamePreviewCache.GetDirectoryPath(root.Path);
        var renderer = new FontNamePreviewTestRenderer();
        await using (var cache = new FontNamePreviewCache(path, renderer))
        {
            var preview = await cache.GetPreviewAsync(Request(), CancellationToken.None);
            var file = Assert.Single(Directory.GetFiles(path));
            var size = new FileInfo(file).Length;
            var nested = Directory.CreateDirectory(Path.Combine(path, "nested"));
            string[] preserved =
            [
                Path.Combine(path, "user.afnp"),
                Path.Combine(path, new string('x', 64) + ".afnp"),
                Path.ChangeExtension(file, ".tmp"),
                Path.Combine(nested.FullName, Path.GetFileName(file))
            ];
            foreach (var other in preserved)
            {
                await File.WriteAllTextAsync(other, "keep");
            }
            File.WriteAllBytes(Path.Combine(path, new string('a', 64) + ".afnp"), [1, 2]);

            var commits = 0;
            using var cancellation = new CancellationTokenSource();
            var result = await cache.ClearDiskAsync(root.Path, () =>
            {
                commits++;
                cancellation.Cancel();
            }, cancellation.Token);

            Assert.Equal((size + 2, 0), result);
            Assert.Equal(1, commits);
            Assert.Equal((0L, 0), await cache.ClearDiskAsync(root.Path, () => Assert.Fail(), CancellationToken.None));
            foreach (var other in preserved)
            {
                Assert.Equal("keep", await File.ReadAllTextAsync(other, CancellationToken.None));
            }
            Assert.Same(preview, await cache.GetPreviewAsync(Request(), CancellationToken.None));
            Assert.False(File.Exists(file));
        }

        await using var reopened = new FontNamePreviewCache(path, renderer);
        await reopened.GetPreviewAsync(Request(), CancellationToken.None);
        Assert.Equal(2, renderer.RenderCount);
    }

    /// <summary>A missing disk cache is never created by cleanup. A wrong root or rejected commit cannot delete files.</summary>
    [Fact]
    public async Task ClearDiskChecksOwnershipAndRespectsCancellationBeforeCommit()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var path = FontNamePreviewCache.GetDirectoryPath(root.Path);
        await using var cache = new FontNamePreviewCache(path, new FontNamePreviewTestRenderer(), diskBudgetBytes: 1);
        Assert.Equal((0L, 0), await cache.ClearDiskAsync(root.Path, () => Assert.Fail(), CancellationToken.None));
        Assert.False(Directory.Exists(path));
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, new string('a', 64) + ".afnp");
        await File.WriteAllTextAsync(file, "keep");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cache.ClearDiskAsync(path, () => Assert.Fail(), CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cache.ClearDiskAsync(root.Path, () => throw new OperationCanceledException(), CancellationToken.None));
        Assert.Equal("keep", await File.ReadAllTextAsync(file));
    }

    /// <summary>Links cannot redirect cleanup to an external directory or file.</summary>
    [Fact]
    public async Task ClearDiskSkipsFileLinksAndRejectsDirectoryLinks()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var root = new TemporaryWorkbenchDirectory();
        using var outside = new TemporaryWorkbenchDirectory();
        var path = FontNamePreviewCache.GetDirectoryPath(root.Path);
        Directory.CreateDirectory(path);
        var external = Path.Combine(outside.Path, new string('A', 64) + ".afnp");
        await File.WriteAllTextAsync(external, "keep");
        var link = Path.Combine(path, Path.GetFileName(external));
        File.CreateSymbolicLink(link, external);
        await using var cache = new FontNamePreviewCache(path, new FontNamePreviewTestRenderer());
        Assert.Equal((0L, 0), await cache.ClearDiskAsync(root.Path, () => Assert.Fail(), CancellationToken.None));
        Assert.NotNull(new FileInfo(link).LinkTarget);
        File.Delete(link);
        Directory.Delete(path);
        Directory.CreateSymbolicLink(path, outside.Path);
        await Assert.ThrowsAsync<IOException>(() => cache.ClearDiskAsync(root.Path, () => Assert.Fail(), CancellationToken.None));
        Assert.Equal("keep", await File.ReadAllTextAsync(external));
    }

    /// <summary>Changes to an entry between scan and commit report a partial failure without preventing other deletions.</summary>
    [Fact]
    public async Task ClearDiskRechecksEachCandidateAndReportsPartialFailure()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var path = FontNamePreviewCache.GetDirectoryPath(root.Path);
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, new string('a', 64) + ".afnp");
        var changed = Path.Combine(path, new string('b', 64) + ".afnp");
        File.WriteAllBytes(file, [1, 2, 3]);
        File.WriteAllBytes(changed, [4, 5]);
        await using var cache = new FontNamePreviewCache(path, new FontNamePreviewTestRenderer());
        var result = await cache.ClearDiskAsync(root.Path, () =>
        {
            File.Delete(changed);
            Directory.CreateDirectory(changed);
        }, CancellationToken.None);
        Assert.Equal((3L, 1), result);
        Assert.False(File.Exists(file));
        Assert.True(Directory.Exists(changed));
    }

    /// <summary>Disposal cancels queued cleanup, then waits for the cleanup that has already entered commit.</summary>
    [Fact]
    public async Task DisposeWaitsForCommittedCleanupAndCancelsQueuedCleanup()
    {
        using var root = new TemporaryWorkbenchDirectory();
        var path = FontNamePreviewCache.GetDirectoryPath(root.Path);
        var cache = new FontNamePreviewCache(path, new FontNamePreviewTestRenderer());
        using var release = new ManualResetEventSlim();
        var released = release.WaitHandle;
        Task? disposal = null;
        try
        {
            await cache.GetPreviewAsync(Request(), CancellationToken.None);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var clearing = cache.ClearDiskAsync(root.Path, () =>
            {
                entered.SetResult();
                Assert.True(released.WaitOne(TimeSpan.FromSeconds(5)));
            }, CancellationToken.None);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var queued = cache.ClearDiskAsync(root.Path, () => Assert.Fail(), CancellationToken.None);
            disposal = cache.DisposeAsync().AsTask();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(disposal.IsCompleted);
            release.Set();
            Assert.True((await clearing).DeletedBytes > 0);
        }
        finally
        {
            release.Set();
            await (disposal ?? cache.DisposeAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Empty(Directory.GetFiles(path));
    }

    /// <summary>The cache reuses masks across application instances. Only the font identity is parsed when it is hit.</summary>
    [Fact]
    public async Task ASecondInstanceLoadsTheVerifiedDiskPreviewWithoutRendering()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        FontNamePreview first;
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            first = Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None));
        }
        Assert.Single(Directory.GetFiles(directory.Path, "*.afnp"));
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            var second = Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None));
            Assert.Equal(first.Alpha.ToArray(), second.Alpha.ToArray());
            Assert.Equal(first.LogicalWidth, second.LogicalWidth);
            Assert.Equal(first.LogicalHeight, second.LogicalHeight);
        }
        Assert.Equal(1, renderer.RenderCount);
        Assert.Equal(2, renderer.ResolveCount);
        Assert.Equal(2, renderer.DisposedFaceCount);
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>The parsing and generation processes can only be performed once per request.</summary>
    [Fact]
    public async Task ConcurrentCallersShareOneGeneration()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renderer = new FontNamePreviewTestRenderer
        {
            RenderHandler = (request, token) =>
            {
                entered.TrySetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(5), token));
                return Preview(request);
            }
        };
        await using var cache = new FontNamePreviewCache(directory.Path, renderer);
        var first = cache.GetPreviewAsync(Request(), CancellationToken.None).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var others = Enumerable.Range(0, 12).Select(_ => cache.GetPreviewAsync(Request(), CancellationToken.None).AsTask()).ToArray();
        release.Set();
        var results = await Task.WhenAll(others.Append(first)).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.Equal(1, renderer.ResolveCount);
        Assert.Equal(1, renderer.RenderCount);
        Assert.Equal(1, renderer.DisposedFaceCount);
    }

    /// <summary>The actual font identity, text, variants, size, and changes related to DPI render the old cache ineffective.</summary>
    [Fact]
    public async Task AChangedFingerprintOrRequestDoesNotReuseTheOldPreview()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        await using var cache = new FontNamePreviewCache(directory.Path, renderer);
        var request = Request();
        await cache.GetPreviewAsync(request, CancellationToken.None);
        await cache.GetPreviewAsync(request, CancellationToken.None);
        Assert.Equal(1, renderer.RenderCount);
        renderer.Fingerprint = "font-name-alpha8-v2:fixture-font-b";
        await cache.GetPreviewAsync(request, CancellationToken.None);
        await cache.GetPreviewAsync(request with { Text = "Bold" }, CancellationToken.None);
        await cache.GetPreviewAsync(request with { FontSize = 16 }, CancellationToken.None);
        await cache.GetPreviewAsync(request with { RenderScale = 2 }, CancellationToken.None);
        await cache.GetPreviewAsync(request with { MaxWidth = 120 }, CancellationToken.None);
        await cache.GetPreviewAsync(request with { Variant = request.Variant!.Value with { Weight = 700 } }, CancellationToken.None);
        Assert.Equal(7, renderer.RenderCount);
    }

    /// <summary>All corrupted portions of the illegal headers, truncations, and masks have been regenerate.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CorruptDiskEntriesAreReplacedWithAValidPreview(int corruption)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            await cache.GetPreviewAsync(Request(), CancellationToken.None);
        }
        var path = Assert.Single(Directory.GetFiles(directory.Path, "*.afnp"));
        var bytes = await File.ReadAllBytesAsync(path);
        if (corruption == 0)
        {
            bytes[0] ^= 0x80;
        }
        else if (corruption == 1)
        {
            bytes = bytes[..^1];
        }
        else
        {
            bytes[^1] ^= 0x40;
        }
        await File.WriteAllBytesAsync(path, bytes);
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            Assert.Equal(Preview(Request()).Alpha.ToArray(),
                Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None)).Alpha.ToArray());
        }
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            await cache.GetPreviewAsync(Request(), CancellationToken.None);
        }
        Assert.Equal(2, renderer.RenderCount);
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>Canceling one menu request does not cancel the generation that is shared with other parties.</summary>
    [Fact]
    public async Task CancellingOneCallerDoesNotCancelSharedGeneration()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var release = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renderer = new FontNamePreviewTestRenderer
        {
            RenderHandler = (request, token) =>
            {
                entered.TrySetResult();
                Assert.True(release.Wait(TimeSpan.FromSeconds(5), token));
                return Preview(request);
            }
        };
        await using var cache = new FontNamePreviewCache(directory.Path, renderer);
        var first = cache.GetPreviewAsync(Request(), cancellation.Token).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = cache.GetPreviewAsync(Request(), CancellationToken.None).AsTask();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(second.IsCompleted);
        release.Set();
        Assert.IsType<FontNamePreview>(await second.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, renderer.RenderCount);
    }

    /// <summary>Disabling services allows for the cancellation of ongoing and pending tasks. This also releases font handles, enabling background cleanup to take place.</summary>
    [Fact]
    public async Task DisposingCancelsRunningAndQueuedRequestsAndReleasesTheirFaces()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renderer = new FontNamePreviewTestRenderer
        {
            RenderHandler = (request, token) =>
            {
                entered.TrySetResult();
                release.Wait(token);
                return Preview(request);
            }
        };
        var cache = new FontNamePreviewCache(directory.Path, renderer, maxConcurrentGenerations: 1);
        var running = cache.GetPreviewAsync(Request(), CancellationToken.None).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queued = cache.GetPreviewAsync(Request() with { Text = "Other" }, CancellationToken.None).AsTask();
        await cache.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        Assert.Equal(1, renderer.RenderCount);
        Assert.Equal(1, renderer.DisposedFaceCount);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => cache.GetPreviewAsync(Request(), CancellationToken.None).AsTask());
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>Writable disk paths still provide reusable memory masks.</summary>
    [Fact]
    public async Task AnUnwritableCacheDirectoryStillReturnsAndReusesTheMemoryPreview()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var blockedPath = Path.Combine(directory.Path, "occupied-file");
        await File.WriteAllTextAsync(blockedPath, "occupied");
        var renderer = new FontNamePreviewTestRenderer();
        await using var cache = new FontNamePreviewCache(blockedPath, renderer);
        var first = await cache.GetPreviewAsync(Request(), CancellationToken.None);
        var second = await cache.GetPreviewAsync(Request(), CancellationToken.None);
        Assert.IsType<FontNamePreview>(first);
        Assert.Same(first, second);
        Assert.Equal(1, renderer.RenderCount);
        Assert.Equal("occupied", await File.ReadAllTextAsync(blockedPath));
    }

    /// <summary>When disk capacity is limited, the least recently used items will be removed. The usage order will be updated accordingly.</summary>
    [Fact]
    public async Task TheDiskBudgetEvictsTheLeastRecentlyUsedPreview()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        await using (var probe = new FontNamePreviewCache(directory.Path, renderer))
        {
            await probe.GetPreviewAsync(Request(), CancellationToken.None);
        }
        var entryBytes = new FileInfo(Assert.Single(Directory.GetFiles(directory.Path, "*.afnp"))).Length;
        var second = Request() with { Text = "Second" };
        var third = Request() with { Text = "Third" };
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer, memoryBudgetBytes: 0, diskBudgetBytes: entryBytes * 2))
        {
            await cache.GetPreviewAsync(second, CancellationToken.None);
            await cache.GetPreviewAsync(Request(), CancellationToken.None);
            await cache.GetPreviewAsync(third, CancellationToken.None);
            Assert.Equal(2, Directory.GetFiles(directory.Path, "*.afnp").Length);
            Assert.True(Directory.GetFiles(directory.Path, "*.afnp").Sum(path => new FileInfo(path).Length) <= entryBytes * 2);
            var renders = renderer.RenderCount;
            await cache.GetPreviewAsync(Request(), CancellationToken.None);
            Assert.Equal(renders, renderer.RenderCount);
            await cache.GetPreviewAsync(second, CancellationToken.None);
            Assert.Equal(renders + 1, renderer.RenderCount);
        }
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    /// <summary>When the disk cache is turned off and the memory capacity is insufficient, the mask will not be stored indefinitely.</summary>
    [Fact]
    public async Task APreviewLargerThanTheMemoryAndDiskBudgetsIsNotRetained()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        await using var cache = new FontNamePreviewCache(directory.Path, renderer, memoryBudgetBytes: 1, diskBudgetBytes: 1);
        Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None));
        Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None));
        Assert.Equal(2, renderer.RenderCount);
        Assert.Empty(Directory.GetFiles(directory.Path, "*.afnp"));
    }

    /// <summary>The memory budget will eliminate the least recently used items, and memory hits will update the usage order.</summary>
    [Fact]
    public async Task TheMemoryBudgetEvictsTheLeastRecentlyUsedPreview()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        await using var cache = new FontNamePreviewCache(directory.Path, renderer, memoryBudgetBytes: 1024, diskBudgetBytes: 0);
        var second = Request() with { Text = "Second" };
        await cache.GetPreviewAsync(Request(), CancellationToken.None);
        await cache.GetPreviewAsync(second, CancellationToken.None);
        await cache.GetPreviewAsync(Request() with { Text = "Third" }, CancellationToken.None);
        await cache.GetPreviewAsync(Request(), CancellationToken.None);
        await cache.GetPreviewAsync(Request() with { Text = "Fourth" }, CancellationToken.None);
        Assert.Equal(4, renderer.RenderCount);
        await cache.GetPreviewAsync(Request(), CancellationToken.None);
        Assert.Equal(4, renderer.RenderCount);
        await cache.GetPreviewAsync(second, CancellationToken.None);
        Assert.Equal(5, renderer.RenderCount);
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    /// <summary>Even if the validation code is valid, images with illegal dimensions and lengths must not be stored in memory.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task InvalidDimensionsAreRejectedEvenWhenTheChecksumMatches(int corruption)
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer();
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            await cache.GetPreviewAsync(Request(), CancellationToken.None);
        }
        var path = Assert.Single(Directory.GetFiles(directory.Path, "*.afnp"));
        var bytes = await File.ReadAllBytesAsync(path);
        if (corruption == 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), int.MaxValue);
        }
        else if (corruption == 1)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32), 7);
        }
        else
        {
            BinaryPrimitives.WriteDoubleLittleEndian(bytes.AsSpan(16), double.NaN);
        }
        SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
        await File.WriteAllBytesAsync(path, bytes);
        await using (var cache = new FontNamePreviewCache(directory.Path, renderer))
        {
            Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None));
        }
        Assert.Equal(2, renderer.RenderCount);
    }

    /// <summary>Generation failed. All shared requests have been completed, and the fonts have been released. You can try again next time.</summary>
    [Fact]
    public async Task AFailedGenerationReleasesItsFaceAndAllowsRetry()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var renderer = new FontNamePreviewTestRenderer
        {
            RenderHandler = (_, _) => throw new InvalidOperationException("Fixture render failure")
        };
        await using var cache = new FontNamePreviewCache(directory.Path, renderer);
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetPreviewAsync(Request(), CancellationToken.None).AsTask());
        Assert.Equal(1, renderer.DisposedFaceCount);
        renderer.RenderHandler = PreviewWithCancellation;
        Assert.IsType<FontNamePreview>(await cache.GetPreviewAsync(Request(), CancellationToken.None));
        Assert.Equal(2, renderer.RenderCount);
        Assert.Equal(2, renderer.DisposedFaceCount);
    }

    /// <summary>The expensive process involved in generating different fonts only consumes a limited number of background tasks.</summary>
    [Fact]
    public async Task DifferentRequestsRespectTheGenerationConcurrencyLimit()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        using var entered = new CountdownEvent(2);
        using var release = new ManualResetEventSlim();
        var countsGate = new Lock();
        var active = 0;
        var maximum = 0;
        var renderer = new FontNamePreviewTestRenderer
        {
            RenderHandler = (request, token) =>
            {
                lock (countsGate)
                {
                    ++active;
                    maximum = Math.Max(maximum, active);
                }
                if (entered.CurrentCount > 0)
                {
                    entered.Signal();
                }
                try
                {
                    Assert.True(release.Wait(TimeSpan.FromSeconds(5), token));
                    return Preview(request);
                }
                finally
                {
                    lock (countsGate)
                    {
                        --active;
                    }
                }
            }
        };
        await using var cache = new FontNamePreviewCache(directory.Path, renderer);
        var tasks = Enumerable.Range(0, 4)
            .Select(index => cache.GetPreviewAsync(Request() with { Text = index.ToString(CultureInfo.InvariantCulture) }, CancellationToken.None).AsTask()).ToArray();
        Assert.True(await Task.Run(() => entered.Wait(TimeSpan.FromSeconds(5))));
        Assert.Equal(2, renderer.RenderCount);
        release.Set();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, maximum);
        Assert.Equal(4, renderer.DisposedFaceCount);
    }

    private static FontNamePreviewRequest Request() => new("Fixture", new SubtitleFontVariant
    {
        Name = "Regular", PostScriptName = "Fixture-Regular"
    }, "Fixture", 14, 1, 280);

    private static FontNamePreview Preview(FontNamePreviewRequest request) =>
        new(4, 2, 4 / request.RenderScale, 2 / request.RenderScale, new byte[] { 0, 10, 100, 255, 255, 100, 10, 0 });

    private static FontNamePreview PreviewWithCancellation(FontNamePreviewRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Preview(request);
    }
}
