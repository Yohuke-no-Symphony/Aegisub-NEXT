using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelinePlaybackRangeUiTests
{
    [AvaloniaFact]
    public void RulerTimestampAppearsOnClickAndDragAndHonorsAppearanceSettings()
    {
        using var timeline = new SubtitleTimelineControl { PixelsPerSecond = 120 };
        var window = new Window { Width = 720, Height = 220, Content = timeline };
        window.Show();
        try
        {
            window.UpdateLayout();
            var second = new Point(timeline.HeaderWidth + 120, 12);
            var third = new Point(timeline.HeaderWidth + 240, 12);
            Assert.Null(timeline.TimestampTooltipTime);

            window.MouseDown(second, MouseButton.Left);
            Assert.Equal(new MediaTime(1), timeline.Position);
            Assert.Null(timeline.TimestampTooltipTime);
            window.MouseUp(second, MouseButton.Left);
            Assert.Equal(new MediaTime(1), timeline.TimestampTooltipTime);

            timeline.ShowTimestampOnClick = false;
            Assert.Null(timeline.TimestampTooltipTime);
            window.MouseDown(second, MouseButton.Left);
            window.MouseUp(second, MouseButton.Left);
            Assert.Null(timeline.TimestampTooltipTime);

            window.MouseDown(second, MouseButton.Left);
            window.MouseMove(second + new Vector(1, 0), RawInputModifiers.LeftMouseButton);
            Assert.Null(timeline.TimestampTooltipTime);
            window.MouseMove(third, RawInputModifiers.LeftMouseButton);
            Assert.Equal(new MediaTime(2), timeline.TimestampTooltipTime);
            timeline.ShowDragTimestampTooltip = false;
            Assert.Null(timeline.TimestampTooltipTime);
            timeline.ShowDragTimestampTooltip = true;
            Assert.Equal(new MediaTime(2), timeline.TimestampTooltipTime);
            window.MouseUp(third, MouseButton.Left);
            Assert.Null(timeline.TimestampTooltipTime);
            Assert.Equal(new MediaTime(2), timeline.Position);

            window.MouseDown(second, MouseButton.Left);
            window.MouseMove(third, RawInputModifiers.LeftMouseButton);
            Assert.Equal(new MediaTime(2), timeline.TimestampTooltipTime);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Assert.Null(timeline.TimestampTooltipTime);
            window.MouseUp(third, MouseButton.Left);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ClickingTimelineSpaceShowsTheNewTimeAndExpires()
    {
        using var timeline = new SubtitleTimelineControl { PixelsPerSecond = 120 };
        var window = new Window { Width = 720, Height = 220, Content = timeline };
        window.Show();
        try
        {
            window.UpdateLayout();
            var ruler = new Point(timeline.HeaderWidth + 120, 12);
            var body = new Point(timeline.HeaderWidth + 240, 140);
            window.MouseDown(ruler, MouseButton.Left);
            window.MouseUp(ruler, MouseButton.Left);
            Assert.Equal(new MediaTime(1), timeline.TimestampTooltipTime);
            window.MouseDown(body, MouseButton.Left);
            window.MouseUp(body, MouseButton.Left);
            Assert.Equal(new MediaTime(2), timeline.Position);
            Assert.Equal(new MediaTime(2), timeline.TimestampTooltipTime);

            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (timeline.TimestampTooltipTime.HasValue)
            {
                Assert.True(DateTime.UtcNow < deadline);
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ShiftClickAndReverseDragSelectOnlyOnReleaseAndBlankClickClears()
    {
        using var timeline = new SubtitleTimelineControl { PixelsPerSecond = 120, Position = new(1) };
        var window = new Window { Width = 720, Height = 220, Content = timeline };
        var selected = new List<MediaTimeRange>();
        var seeks = new List<MediaTime>();
        var cleared = 0;
        timeline.PlaybackRangeSelected += selected.Add;
        timeline.PlaybackRangeCleared += (_, _) => cleared++;
        timeline.SeekRequested += (_, e) => seeks.Add(e.Time);
        window.Show();
        try
        {
            window.UpdateLayout();
            var origin = timeline.HeaderWidth;
            var second = new Point(origin + 240, 12);
            var third = new Point(origin + 360, 12);
            window.MouseDown(second, MouseButton.Left, RawInputModifiers.Shift);
            Assert.Null(timeline.PlaybackRange);
            window.MouseUp(second, MouseButton.Left, RawInputModifiers.Shift);
            Assert.Equal(new MediaTimeRange(new(1), new(2)), Assert.Single(selected));

            window.MouseDown(third, MouseButton.Left, RawInputModifiers.Shift);
            window.MouseMove(second, RawInputModifiers.Shift | RawInputModifiers.LeftMouseButton);
            Assert.Single(selected);
            window.MouseUp(second, MouseButton.Left, RawInputModifiers.Shift);
            Assert.Equal(new MediaTimeRange(new(2), new(3)), timeline.PlaybackRange);
            Assert.Equal(2, selected.Count);
            Assert.Empty(seeks);

            window.MouseDown(third, MouseButton.Left, RawInputModifiers.Shift);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.MouseUp(third, MouseButton.Left, RawInputModifiers.Shift);
            Assert.Equal(2, selected.Count);

            var body = new Point(origin + 120, 140);
            window.MouseDown(body, MouseButton.Left);
            window.MouseUp(body, MouseButton.Left);
            Assert.Equal(1, cleared);
            Assert.Null(timeline.PlaybackRange);
            Assert.Equal(new MediaTime(1), Assert.Single(seeks));
        }
        finally
        {
            window.Close();
        }
    }
}
