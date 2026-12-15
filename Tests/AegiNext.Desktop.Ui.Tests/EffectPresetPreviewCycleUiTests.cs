using System.Collections.Concurrent;
using AegiNext.Core.Timing;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>When verifying the pressure across the boundary area, the frame that has been processed will not be overwritten by the next frame in the cycle.</summary>
public sealed class EffectPresetPreviewCycleUiTests
{
    /// <summary>There is still one item pending processing for each card. First, the entire interface should be closed, and then a new cycle can begin from scratch.</summary>
    [AvaloniaFact]
    public async Task BusyUiPresentsTheClosingFrameBeforeAnyFrameFromTheNextCycle()
    {
        var drains = new ConcurrentQueue<Action>();
        await using var host = await EffectPresetPanelTestHost.CreateAsync(postDrain: drains.Enqueue);
        await host.View.PreviewCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Drain(drains);
        host.Flush();
        var card = host.Card("fade-out");
        var source = host.Session.DocumentSnapshot;
        host.Window.FocusManager.Focus(null);
        host.Window.MouseMove(host.Center(card));
        host.Flush();
        await host.WaitUntilAsync(() => host.Renderer.Rendered.Any(frame => frame.Request.PresetId == "fade-out" && frame.Position == MediaTime.Zero));
        await Task.Delay(TimeSpan.FromMilliseconds(1300), TestContext.Current.CancellationToken);
        host.Flush();
        Assert.Single(drains);
        Assert.Equal(1, host.View.PendingPreviewCount);
        var previousStarts = host.Renderer.Rendered.Count(frame => frame.Request.PresetId == "fade-out" && frame.Position == MediaTime.Zero);
        Assert.True(drains.TryDequeue(out var presentClosing));
        presentClosing();

        Assert.True(card.IsPreviewAnimating);
        Assert.Equal(new MediaTime(23, 24), card.PresentedPosition);
        await host.WaitUntilAsync(() => host.Renderer.Rendered.Count(frame => frame.Request.PresetId == "fade-out" && frame.Position == MediaTime.Zero) > previousStarts);
        Drain(drains);
        Assert.True(card.PresentedPosition < new MediaTime(3, 10));
        host.Window.MouseMove(new(2, 2));
        host.Flush();
        await host.View.PreviewCompletion.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Drain(drains);
        Assert.Equal(new MediaTime(1, 2), card.PresentedPosition);
        Assert.False(card.IsPreviewAnimating);
        Assert.Same(source, host.Session.DocumentSnapshot);
        Assert.False(host.Session.Editor.CanUndo);
    }

    private static void Drain(ConcurrentQueue<Action> drains)
    {
        while (drains.TryDequeue(out var action))
        {
            action();
        }
    }
}
