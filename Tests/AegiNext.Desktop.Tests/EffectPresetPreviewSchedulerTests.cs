using System.Threading.Channels;
using AegiNext.Core.Effects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Rendering;

namespace AegiNext.Desktop.Tests;

/// <summary>Verify the fair queue, lifecycle, and double late results of the preview worker.</summary>
public sealed class EffectPresetPreviewSchedulerTests
{
    /// <summary>Slow rendering allows the end image to be delivered even after spanning the entire cycle duration. However, it is not possible to directly jump to the next cycle, which could result in the loss of all exit scenes.</summary>
    [Fact]
    public async Task RenderDelayAcrossTheCycleDeliversTheClosingFrameBeforeRestarting()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result),
            createRenderer: () => new EffectPresetPreviewTestRenderer((_, position, token) =>
            {
                if (position == MediaTime.Zero)
                {
                    entered.TrySetResult();
                    Assert.True(unblock.Wait(TimeSpan.FromSeconds(5), token));
                }
                return new(1, 1, [0, 0, 0, 255]);
            }));
        var request = EffectPresetPreviewTestSources.Request(source: BuiltinEffectScripts.Get("fade-out").Source);
        try
        {
            scheduler.UpdateVisible([request]);
            await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.SetActive(request.PresetId);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(TimeSpan.FromMilliseconds(1200));
            unblock.Set();
            var first = await Next(inbox.Reader, result => result.IsAnimated);
            var closing = await Next(inbox.Reader, result => result.IsAnimated);

            Assert.Equal(MediaTime.Zero, first.Position);
            Assert.Equal(new MediaTime(23, 24), closing.Position);
            var restarted = await Next(inbox.Reader, result => result.IsAnimated);
            Assert.Equal(MediaTime.Zero, restarted.Position);
        }
        finally
        {
            unblock.Set();
        }
    }

    /// <summary>It can be seen that for static cards, the average usage time is relatively short. Repeated synchronization and reattachment reuse of bounded static cache are also common.</summary>
    [Fact]
    public async Task StaticCardsUseTheMidpointAndReuseCachedPostersAfterReattachment()
    {
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        var created = new TaskCompletionSource<EffectPresetPreviewTestRenderer>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result), createRenderer: () =>
        {
            var renderer = new EffectPresetPreviewTestRenderer();
            created.SetResult(renderer);
            return renderer;
        });
        var a = EffectPresetPreviewTestSources.Request("a");
        var b = EffectPresetPreviewTestSources.Request("b", source: BuiltinEffectScripts.Get("fade-out").Source);
        scheduler.UpdateVisible([a, b]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var first = await Next(inbox.Reader, result => result.Request.PresetId == "a");
        var second = await Next(inbox.Reader, result => result.Request.PresetId == "b");
        var renderer = await created.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new MediaTime(1, 2), first.Position);
        Assert.Equal(first.Position, second.Position);
        Assert.False(first.IsAnimated);
        Assert.True(scheduler.IsCurrent(first));
        scheduler.UpdateVisible([a, b]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, renderer.Calls.Count);
        scheduler.Invalidate();
        Assert.False(scheduler.IsCurrent(first));
        scheduler.UpdateVisible([a, b]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var reattached = await Next(inbox.Reader, result => result.Request.PresetId == "a");

        Assert.NotEqual(first.Generation, reattached.Generation);
        Assert.False(scheduler.IsCurrent(first));
        Assert.True(scheduler.IsCurrent(reattached));
        Assert.Equal(2, renderer.Calls.Count);
        Assert.Equal(2, scheduler.CacheStatistics.Hits);
    }

    /// <summary>Exit the visible area to cancel the current task. Only the latest requests that are still visible will be rendered.</summary>
    [Fact]
    public async Task VisibleReplacementCancelsOldWorkAndKeepsOneOwningThread()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        var created = new TaskCompletionSource<EffectPresetPreviewTestRenderer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result), createRenderer: () =>
        {
            var renderer = new EffectPresetPreviewTestRenderer((request, _, token) =>
            {
                if (request.PresetId == "a")
                {
                    entered.SetResult();
                    Assert.True(unblock.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                }
                token.ThrowIfCancellationRequested();
                return new(1, 1, [0, 0, 0, 255]);
            });
            created.SetResult(renderer);
            return renderer;
        });
        try
        {
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("a")]);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("b")]);
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("c")]);
            unblock.Set();
            await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            var result = await Next(inbox.Reader, _ => true);
            var renderer = await created.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal("c", result.Request.PresetId);
            Assert.Collection(renderer.Calls,
                call => Assert.Equal("a", call.Request.PresetId),
                call => Assert.Equal("c", call.Request.PresetId));
            Assert.Equal(1, renderer.MaximumConcurrency);
            Assert.All(renderer.Calls, call => Assert.Equal(renderer.CreationThread, call.Thread));
            await scheduler.DisposeAsync();
            Assert.Equal(renderer.CreationThread, renderer.DisposalThread);
            Assert.Equal(0, scheduler.CacheStatistics.Bytes);
        }
        finally
        {
            unblock.Set();
            await scheduler.DisposeAsync();
        }
    }

    /// <summary>The rapid switching between A, B, and A causes the previously displayed animations to become ineffective permanently. During this period, the poster cannot cover any of the frames at all.</summary>
    [Fact]
    public async Task AnimationGenerationsRejectEarlierDispatchesAfterReturningToTheSameCard()
    {
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result),
            createRenderer: () => new EffectPresetPreviewTestRenderer());
        scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("a"), EffectPresetPreviewTestSources.Request("b")]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var poster = await Next(inbox.Reader, result => result.Request.PresetId == "a");
        scheduler.SetActive("a");
        var first = await Next(inbox.Reader, result => result.IsAnimated && result.Request.PresetId == "a");

        Assert.False(scheduler.Completion.IsCompleted);
        Assert.False(scheduler.IsCurrent(poster));
        Assert.True(scheduler.IsCurrent(first));
        scheduler.SetActive("b");
        _ = await Next(inbox.Reader, result => result.IsAnimated && result.Request.PresetId == "b");
        scheduler.SetActive("a");
        var returning = await Next(inbox.Reader, result => result.IsAnimated && result.Request.PresetId == "a" && result.Generation != first.Generation);

        Assert.False(scheduler.IsCurrent(first));
        Assert.True(scheduler.IsCurrent(returning));
        Assert.NotEqual(first.Generation, returning.Generation);
        scheduler.SetActive(null);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var restored = await Next(inbox.Reader, result => !result.IsAnimated && result.Request.PresetId == "a");

        Assert.False(scheduler.IsCurrent(returning));
        Assert.True(scheduler.IsCurrent(restored));
        Assert.Equal(new MediaTime(1, 2), restored.Position);
    }

    /// <summary>The actual playback continues after the exit, and synchronization is maintained across different domains without restarting. Reattachment attempts fail if it has already been attempted during the previous exit process.</summary>
    [Fact]
    public async Task RealAnimationVisitsTheOutroAndLoopsWhileTheSameVisibleTargetIsRefreshed()
    {
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result));
        var request = EffectPresetPreviewTestSources.Request(source: BuiltinEffectScripts.Get("fade-in-out").Source);
        scheduler.UpdateVisible([request]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var poster = await Next(inbox.Reader, _ => true);
        scheduler.SetActive(request.PresetId);
        var first = await Next(inbox.Reader, result => result.IsAnimated);
        Assert.Equal(MediaTime.Zero, first.Position);
        Assert.Null(first.Error);
        EffectPresetPreviewResult? outro = null;
        var previous = first;
        EffectPresetPreviewResult loop;
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            while (true)
            {
                scheduler.UpdateVisible([request]);
                scheduler.SetActive(request.PresetId);
                var current = await inbox.Reader.ReadAsync(cancellation.Token);
                Assert.True(current.IsAnimated);
                Assert.Null(current.Error);
                Assert.Equal(first.Generation, current.Generation);
                Assert.True(scheduler.IsCurrent(current));
                if (current.Position >= new MediaTime(9, 10))
                {
                    outro = current;
                }
                if (current.Position < previous.Position)
                {
                    loop = current;
                    break;
                }
                previous = current;
            }
        }

        Assert.NotNull(outro);
        Assert.NotEqual(poster.Frame!.Pixels.ToArray(), outro.Frame!.Pixels.ToArray());
        Assert.True(loop.Position >= MediaTime.Zero && loop.Position <= new MediaTime(1, 4));
        scheduler.Invalidate();
        Assert.False(scheduler.IsCurrent(outro));
        scheduler.UpdateVisible([request]);
        scheduler.SetActive(request.PresetId);
        var reopened = await Next(inbox.Reader, result => result.IsAnimated && result.Generation != first.Generation);
        Assert.Equal(MediaTime.Zero, reopened.Position);
        Assert.False(scheduler.IsCurrent(outro));
        Assert.True(scheduler.IsCurrent(reopened));
        scheduler.SetActive(null);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>Source revisions or DPI replacements will reject the already distributed old frames and generate new static cache entries.</summary>
    [Fact]
    public async Task ChangedSourceAndDpiInvalidatePostedResultsAndTheirStaticCacheIdentity()
    {
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result),
            createRenderer: () => new EffectPresetPreviewTestRenderer());
        scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request()]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var old = await Next(inbox.Reader, _ => true);
        scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request(revision: 2, scaling: 2,
            source: BuiltinEffectScripts.Get("fade-out").Source)]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var current = await Next(inbox.Reader, _ => true);

        Assert.False(scheduler.IsCurrent(old));
        Assert.True(scheduler.IsCurrent(current));
        Assert.Equal(2, scheduler.CacheStatistics.Count);
        Assert.Equal(2, scheduler.CacheStatistics.Misses);
    }

    /// <summary>When the old task ends at the end of the playback cycle, the actual first frame of the new target still starts from zero.</summary>
    [Fact]
    public async Task NewAnimationStartsAtZeroAfterWaitingForASlowCancelledPoster()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result), createRenderer: () =>
            new EffectPresetPreviewTestRenderer((request, _, _) =>
            {
                if (request.PresetId == "old")
                {
                    entered.TrySetResult();
                    Assert.True(unblock.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                }
                return new(1, 1, [0, 0, 0, 255]);
            }));
        try
        {
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("old"), EffectPresetPreviewTestSources.Request("new")]);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.SetActive("new");
            await Task.Delay(TimeSpan.FromMilliseconds(150));
            unblock.Set();
            var first = await Next(inbox.Reader, result => result.IsAnimated && result.Request.PresetId == "new");

            Assert.Equal(MediaTime.Zero, first.Position);
            scheduler.SetActive(null);
            await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            unblock.Set();
        }
    }

    /// <summary>Rendering that is slower than the playback cycle still processes other visible cards in turn, while skipping expired animation frames.</summary>
    [Fact]
    public async Task SlowAnimationRenderingDoesNotStarveOtherVisiblePosters()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result), createRenderer: () =>
            new EffectPresetPreviewTestRenderer((request, _, token) =>
            {
                if (request.PresetId == "a")
                {
                    entered.TrySetResult();
                    Assert.True(unblock.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                }
                Thread.Sleep(TimeSpan.FromMilliseconds(100));
                token.ThrowIfCancellationRequested();
                return new(1, 1, [0, 0, 0, 255]);
            }));
        try
        {
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("a"), EffectPresetPreviewTestSources.Request("b"),
                EffectPresetPreviewTestSources.Request("c")]);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.SetActive("a");
            unblock.Set();
            _ = await Next(inbox.Reader, result => !result.IsAnimated && result.Request.PresetId == "b");
            _ = await Next(inbox.Reader, result => !result.IsAnimated && result.Request.PresetId == "c");
            var latest = await Next(inbox.Reader, result => result.IsAnimated && result.Position >= new MediaTime(3, 24));

            Assert.True(scheduler.IsCurrent(latest));
            Assert.True(latest.Position >= new MediaTime(3, 24) && latest.Position < new MediaTime(1));
            scheduler.SetActive(null);
            await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            unblock.Set();
        }
    }

    /// <summary>After the stop, the posters can be restored. Even if they are canceled by Cutcut again, they still need to be rearranged and delivered eventually.</summary>
    [Fact]
    public async Task ACancelledPosterRestoreIsRetriedWhileAnotherCardAnimates()
    {
        var restoring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var aPosters = 0;
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result),
            new() { StaticCacheBytes = 0 }, () => new EffectPresetPreviewTestRenderer((request, position, token) =>
            {
                if (request.PresetId == "a" && position == new MediaTime(1, 2) && Interlocked.Increment(ref aPosters) == 2)
                {
                    restoring.SetResult();
                    Assert.True(unblock.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                }
                token.ThrowIfCancellationRequested();
                return new(1, 1, [0, 0, 0, 255]);
            }));
        try
        {
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request("a"), EffectPresetPreviewTestSources.Request("b")]);
            await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            while (inbox.Reader.TryRead(out _))
            {
            }
            scheduler.SetActive("a");
            _ = await Next(inbox.Reader, result => result.IsAnimated && result.Request.PresetId == "a");
            scheduler.SetActive(null);
            await restoring.Task.WaitAsync(TimeSpan.FromSeconds(5));
            scheduler.SetActive("b");
            unblock.Set();
            var restored = await Next(inbox.Reader, result => !result.IsAnimated && result.Request.PresetId == "a");

            Assert.Equal(3, aPosters);
            Assert.True(scheduler.IsCurrent(restored));
            scheduler.SetActive(null);
            await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            unblock.Set();
        }
    }

    /// <summary>Temporarily hiding or disabling the function will cancel the slow processing. Even if the renderer ignores this cancellation, it will still not deliver late frames.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidatingOrClosingRejectsLateFramesAndWaitsForNativeDisposal(bool close)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var unblock = new ManualResetEventSlim();
        var results = 0;
        var scheduler = new EffectPresetPreviewScheduler(_ => Interlocked.Increment(ref results), createRenderer: () =>
            new EffectPresetPreviewTestRenderer((_, _, _) =>
            {
                entered.SetResult();
                Assert.True(unblock.Wait(TimeSpan.FromSeconds(5), CancellationToken.None));
                return new(1, 1, [0, 0, 0, 255]);
            }));
        try
        {
            scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request()]);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var completion = scheduler.Completion;
            Task? disposal = null;
            if (close)
            {
                disposal = scheduler.DisposeAsync().AsTask();
                Assert.False(disposal.IsCompleted);
            }
            else
            {
                scheduler.Invalidate();
            }
            unblock.Set();
            await (disposal ?? completion).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0, results);
            Assert.Equal(0, scheduler.CacheStatistics.Count);
        }
        finally
        {
            unblock.Set();
            await scheduler.DisposeAsync();
        }
    }

    /// <summary>The animation has not been written into the full frame cache; stopping playback only restores the existing static posters.</summary>
    [Fact]
    public async Task AnimationFramesBypassTheStaticCacheAndRestoreThePosterOnStop()
    {
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result),
            createRenderer: () => new EffectPresetPreviewTestRenderer());
        scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request()]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var poster = await Next(inbox.Reader, _ => true);
        var bytes = scheduler.CacheStatistics.Bytes;
        scheduler.SetActive("card");
        for (var index = 0; index < 4; index++)
        {
            _ = await Next(inbox.Reader, result => result.IsAnimated);
        }

        Assert.Equal(1, scheduler.CacheStatistics.Count);
        Assert.Equal(bytes, scheduler.CacheStatistics.Bytes);
        Assert.Equal(0, scheduler.CacheStatistics.Hits);
        scheduler.SetActive(null);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var restored = await Next(inbox.Reader, result => !result.IsAnimated);
        Assert.Same(poster.Frame, restored.Frame);
        Assert.Equal(1, scheduler.CacheStatistics.Hits);
    }

    /// <summary>The failed real sample is delivered as card results. The failed animation stops, and the rendering repeats, eventually returning to the idle completion state.</summary>
    [Fact]
    public async Task SpecificSampleFailuresAreDeliveredAndFailedAnimationBecomesIdle()
    {
        var inbox = Channel.CreateUnbounded<EffectPresetPreviewResult>();
        await using var scheduler = new EffectPresetPreviewScheduler(result => inbox.Writer.TryWrite(result));
        scheduler.UpdateVisible([EffectPresetPreviewTestSources.Request(source: EffectPresetPreviewTestSources.RANGE)]);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        var poster = await Next(inbox.Reader, _ => true);

        Assert.Null(poster.Frame);
        Assert.IsType<EffectScriptException>(poster.Error);
        Assert.Contains("whole graphemes", poster.Error.Message, StringComparison.Ordinal);
        scheduler.SetActive("card");
        var animation = await Next(inbox.Reader, result => result.IsAnimated);
        await scheduler.Completion.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(scheduler.IsCurrent(animation));
        Assert.False(scheduler.IsCurrent(poster));
        Assert.Equal(poster.Error.Message, animation.Error!.Message);
        Assert.Equal(0, scheduler.CacheStatistics.Count);
        Assert.False(inbox.Reader.TryRead(out _));
    }

    private static async Task<EffectPresetPreviewResult> Next(ChannelReader<EffectPresetPreviewResult> reader,
        Func<EffectPresetPreviewResult, bool> predicate)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var result = await reader.ReadAsync(cancellation.Token);
            if (predicate(result))
            {
                return result;
            }
        }
    }
}
