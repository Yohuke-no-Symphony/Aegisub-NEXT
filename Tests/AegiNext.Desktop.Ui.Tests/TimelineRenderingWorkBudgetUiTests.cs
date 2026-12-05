using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Media.Analysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class TimelineRenderingWorkBudgetUiTests
{
    [AvaloniaFact]
    public void PlayheadMovesWithoutRepaintingTracksWhenFullSizeBitmapsExceedTheBudget()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl();
        var window = new Window { Width = 1200, Height = 500, Content = timeline };
        window.Show();
        try
        {
            window.SetRenderScaling(2);
            window.UpdateLayout();
            timeline.SetViewport(new(0, 100), 60);
            Assert.False(TimelineDrawingCache.CanCache(timeline.Bounds.Size, 2, 5));
            timeline.Position = new(1);
            using var before = window.CaptureRenderedFrame();
            Assert.NotNull(before);
            var builds = timeline.StaticDrawingBuildCount;
            Assert.True(builds > 0);
            timeline.Position = new(2);
            using var after = window.CaptureRenderedFrame();
            Assert.NotNull(after);
            Assert.Equal(builds, timeline.StaticDrawingBuildCount);
            using var firstStream = new MemoryStream();
            using var lastStream = new MemoryStream();
            before.Save(firstStream, PngBitmapEncoderOptions.Default);
            after.Save(lastStream, PngBitmapEncoderOptions.Default);
            using var first = SkiaSharp.SKBitmap.Decode(firstStream.ToArray());
            using var last = SkiaSharp.SKBitmap.Decode(lastStream.ToArray());
            var firstX = (int)((timeline.HeaderWidth + 100) * window.RenderScaling);
            var lastX = (int)((timeline.HeaderWidth + 200) * window.RenderScaling);
            Assert.NotEqual(first.GetPixel(firstX, 100), last.GetPixel(firstX, 100));
            Assert.Equal(first.GetPixel(firstX, 100), last.GetPixel(lastX, 100));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task HeaderReorderAcrossScreensQueriesOnlyVisibleClipsAndNeverRebuildsTheirIndexesWhileHeld()
    {
        using var environment = new UiTestEnvironment();
        const int CLIPS_PER_TRACK = 384;
        var tracks = Enumerable.Range(0, 24).Select(index => new ProjectTrack { Name = $"Track {index}" }).ToArray();
        var cues = Enumerable.Range(0, tracks.Length * CLIPS_PER_TRACK).Select(index => new SubtitleLine
        {
            Start = new(index % CLIPS_PER_TRACK * 2), End = new(index % CLIPS_PER_TRACK * 2 + 1), Text = $"Clip {index}"
        }).ToArray();
        var document = new ProjectDocument
        {
            Tracks = [.. tracks], Subtitles = [.. cues],
            Layers = [.. cues.Select((cue, index) => new ProjectLayer
            {
                TrackId = tracks[index / CLIPS_PER_TRACK].Id, SubtitleId = cue.Id, Start = cue.Start, End = cue.End
            })]
        };
        ProjectValidator.Validate(document);
        using var timeline = new SubtitleTimelineControl { IsWaveformVisible = false, IsSpectrumVisible = false };
        timeline.SetDocument(document, null, null);
        TimelineTrackReorderEventArgs? request = null;
        var commits = 0;
        timeline.TrackReorderCompleted += (_, e) =>
        {
            commits++;
            request = e;
        };
        var window = new Window { Width = 800, Height = 180, Content = timeline };
        window.Show();
        try
        {
            window.UpdateLayout();
            timeline.SetViewport(new(400, 100), CLIPS_PER_TRACK * 2);
            using (var frame = window.CaptureRenderedFrame())
            {
                Assert.NotNull(frame);
            }
            Capture(timeline);
            var indexes = timeline.VisibleClipIndexBuildCount;
            var beforeWork = timeline.VisibleClipQueryWorkCount;
            var header = timeline.GetTrackHeaderRectangle(tracks[0].Id)!.Value;
            var origin = new Point(60, header.Top + 14);
            Assert.Same(timeline, window.InputHitTest(origin));
            var destination = new Point(60, timeline.Bounds.Height + 5);
            window.MouseDown(origin, MouseButton.Left);
            window.MouseMove(destination);
            Capture(timeline);
            var ranges = timeline.RangeProjectionBuildCount;
            Assert.InRange(timeline.VisibleClipQueryWorkCount - beforeWork, 1, 512);
            Assert.InRange(timeline.VisibleClipProjectionCount, 1, 32);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            var frames = 0;
            var maximum = timeline.ContentHeight - timeline.Viewport.Height;
            while (timeline.Viewport.VerticalOffset < maximum)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Edge scroll stopped at {timeline.Viewport.VerticalOffset} of {maximum}.");
                beforeWork = timeline.VisibleClipQueryWorkCount;
                await Task.Delay(20, TestContext.Current.CancellationToken);
                Dispatcher.UIThread.RunJobs();
                Capture(timeline);
                Assert.InRange(timeline.VisibleClipQueryWorkCount - beforeWork, 0, 1024);
                Assert.InRange(timeline.VisibleClipProjectionCount, 1, 32);
                Assert.Equal(indexes, timeline.VisibleClipIndexBuildCount);
                Assert.Equal(ranges, timeline.RangeProjectionBuildCount);
                Assert.Equal(0, commits);
                frames++;
            }

            Assert.True(frames >= 8);
            Assert.True(timeline.Viewport.VerticalOffset > timeline.Viewport.Height);
            window.MouseUp(destination, MouseButton.Left);
            Assert.Equal(1, commits);
            Assert.NotNull(request);
            Assert.Same(document, request.ExpectedDocument);
            Assert.Equal(tracks[0].Id, request.TrackId);
            Assert.Equal(tracks.Length - 1, request.Index);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void PlaybackPositionReusesVisibleStaticDrawingAndCurveSamples()
    {
        using var environment = new UiTestEnvironment();
        var document = CreateDocument(2048);
        using var timeline = new SubtitleTimelineControl { IsWaveformVisible = false, IsSpectrumVisible = false };
        timeline.SetDocument(document, null, null);
        timeline.TimelineViewState = TimelineEffectClipTestState.ExpandAll(document);
        var window = new Window { Width = 800, Height = 260, Content = timeline };
        window.Show();
        try
        {
            window.UpdateLayout();
            timeline.SetViewport(new(2000, 100), 5000);
            Capture(timeline);
            var builds = timeline.StaticDrawingBuildCount;
            var layouts = timeline.TextLayoutBuildCount;
            var samples = timeline.CurveSampleCount;
            Assert.InRange(timeline.VisibleClipProjectionCount, 1, 8);
            Assert.True(samples > 0);

            for (var frame = 0; frame < 8; frame++)
            {
                timeline.Position = new(2000 + frame, 1);
                Capture(timeline);
            }

            Assert.Equal(builds, timeline.StaticDrawingBuildCount);
            Assert.Equal(layouts, timeline.TextLayoutBuildCount);
            Assert.Equal(samples, timeline.CurveSampleCount);
            timeline.SetViewport(timeline.Viewport with { StartSeconds = 2002 }, 5000);
            Capture(timeline);
            Assert.True(timeline.StaticDrawingBuildCount > builds);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void LiveTimingEndUpdatesOnlyTheOverlayAndNeverRepartitionsTheFullProject()
    {
        using var environment = new UiTestEnvironment();
        var document = CreateDocument(2048);
        var layer = document.Layers[1000];
        using var timeline = new SubtitleTimelineControl { IsWaveformVisible = false, IsSpectrumVisible = false };
        timeline.SetDocument(document, layer.SubtitleId, layer, [layer.Id]);
        var window = new Window { Width = 800, Height = 260, Content = timeline };
        window.Show();
        try
        {
            window.UpdateLayout();
            timeline.SetViewport(new(2000, 100), 5000);
            timeline.SetTimingPreview(new(layer.SubtitleId!.Value, layer.Start, layer.End));
            Capture(timeline);
            var builds = timeline.StaticDrawingBuildCount;
            var ranges = timeline.RangeProjectionBuildCount;
            for (var frame = 0; frame < 8; frame++)
            {
                timeline.SetTimingPreview(new(layer.SubtitleId.Value, layer.Start, layer.End + new MediaTime(frame + 1, 20)));
                Capture(timeline);
            }

            Assert.Equal(builds, timeline.StaticDrawingBuildCount);
            Assert.Equal(ranges, timeline.RangeProjectionBuildCount);
            timeline.SetTimingPreview(null);
            Capture(timeline);
            Assert.Equal(layer.End - layer.Start, new MediaTime(1));
            Assert.Equal(layer.Start, document.Layers[1000].Start);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void OverviewCachesAllClipsAcrossPositionViewportAndLiveEndUpdates()
    {
        using var environment = new UiTestEnvironment();
        var document = CreateDocument(2048);
        var overview = new TimelineOverviewControl();
        var viewport = new TimelineViewport(0, 100, 600, 200);
        var window = new Window { Width = 800, Height = 28, Content = overview, RequestedThemeVariant = ThemeVariant.Light };
        window.Show();
        try
        {
            window.UpdateLayout();
            overview.SetScene(document, viewport, 5000, MediaTime.Zero,
                new(document.Subtitles[0].Id, MediaTime.Zero, new(1)));
            Capture(overview);
            var builds = overview.StaticDrawingBuildCount;
            for (var frame = 1; frame < 8; frame++)
            {
                overview.SetScene(document, viewport with { StartSeconds = frame }, 5000, new(frame),
                    new(document.Subtitles[0].Id, MediaTime.Zero, new(frame + 1)));
                Capture(overview);
            }
            Assert.Equal(builds, overview.StaticDrawingBuildCount);
            window.RequestedThemeVariant = ThemeVariant.Dark;
            Capture(overview);
            Assert.True(overview.StaticDrawingBuildCount > builds);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void SelectionThemePaletteAndAudioVisibilityInvalidateDrawingWithoutRebuildingTheClipIndex()
    {
        using var environment = new UiTestEnvironment();
        var document = CreateDocument(32);
        using var timeline = new SubtitleTimelineControl { IsWaveformVisible = false, IsSpectrumVisible = false };
        timeline.SetDocument(document, null, null);
        var window = new Window { Width = 800, Height = 260, Content = timeline, RequestedThemeVariant = ThemeVariant.Light };
        window.Show();
        try
        {
            window.UpdateLayout();
            Capture(timeline);
            var indexes = timeline.VisibleClipIndexBuildCount;
            var builds = timeline.StaticDrawingBuildCount;
            var layer = document.Layers[1];
            timeline.SetDocument(document, layer.SubtitleId, layer, [layer.Id]);
            Capture(timeline);
            Assert.Equal(indexes, timeline.VisibleClipIndexBuildCount);
            Assert.True(timeline.StaticDrawingBuildCount > builds);
            builds = timeline.StaticDrawingBuildCount;
            window.RequestedThemeVariant = ThemeVariant.Dark;
            Capture(timeline);
            Assert.True(timeline.StaticDrawingBuildCount > builds);
            builds = timeline.StaticDrawingBuildCount;
            timeline.SetClipPalette(new() { SelectedClip = "#FF0000" });
            Capture(timeline);
            Assert.True(timeline.StaticDrawingBuildCount > builds);
            timeline.IsSpectrumVisible = true;
            timeline.IsWaveformVisible = true;
            Capture(timeline);
            Assert.InRange(timeline.CachedDrawingBytes, 1, TimelineDrawingCache.MAX_CONTROL_BYTES);
            timeline.Dispose();
            Assert.Equal(0, timeline.CachedDrawingBytes);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ReplacingLocalSpectrumRetainsTheUnchangedOverviewBitmap()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl();
        var overview = new SpectrogramData(8, 128, MediaTime.Zero, new(1), new byte[8 * 128]);
        var detail = new SpectrogramData(2, 128, new(1), new(1, 2), new byte[2 * 128]);
        var replacement = new SpectrogramData(1024, 128, new(2), new(1, 512), new byte[1024 * 128]);
        var latest = new SpectrogramData(1024, 128, new(3), new(1, 512), new byte[1024 * 128]);
        timeline.SetSpectrogram(null, overview);
        var window = new Window { Width = 640, Height = 240, Content = timeline };
        window.Show();
        try
        {
            Assert.Same(overview, timeline.DisplayedSpectrumOverview);
            var overviewBuilds = timeline.SpectrumOverviewBitmapBuildCount;
            timeline.SetSpectrogram(detail, overview);
            var detailBuilds = timeline.SpectrumBitmapBuildCount;
            timeline.SetSpectrogram(detail, overview);
            Assert.Equal(detailBuilds, timeline.SpectrumBitmapBuildCount);
            timeline.SetSpectrogram(replacement, overview);
            timeline.SetSpectrogram(latest, overview);
            Assert.Same(detail, timeline.DisplayedSpectrum);
            Assert.False(timeline.SpectrumDrawingCompletion.IsCompleted);
            await timeline.SpectrumDrawingCompletion.WaitAsync(TestContext.Current.CancellationToken);
            Assert.Same(latest, timeline.DisplayedSpectrum);
            Assert.Equal(detailBuilds + 1, timeline.SpectrumBitmapBuildCount);
            Assert.Equal(overviewBuilds, timeline.SpectrumOverviewBitmapBuildCount);

            timeline.SetAudioAnalysisDisplay(new() { SpectrumContrast = 2 });
            Assert.Equal(overviewBuilds, timeline.SpectrumOverviewBitmapBuildCount);
            Assert.Equal(detailBuilds + 1, timeline.SpectrumBitmapBuildCount);
            await timeline.SpectrumDrawingCompletion.WaitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(overviewBuilds + 1, timeline.SpectrumOverviewBitmapBuildCount);
            Assert.Equal(detailBuilds + 2, timeline.SpectrumBitmapBuildCount);

            timeline.SetSpectrogram(replacement, overview);
            window.Content = null;
            await timeline.SpectrumDrawingCompletion.WaitAsync(TestContext.Current.CancellationToken);
            Assert.Null(timeline.DisplayedSpectrum);
            Assert.Null(timeline.DisplayedSpectrumOverview);
            window.Content = timeline;
            await timeline.SpectrumDrawingCompletion.WaitAsync(TestContext.Current.CancellationToken);
            Assert.Same(replacement, timeline.DisplayedSpectrum);

            timeline.SetSpectrogram(latest, overview);
            timeline.IsSpectrumVisible = false;
            await timeline.SpectrumDrawingCompletion.WaitAsync(TestContext.Current.CancellationToken);
            Assert.Null(timeline.DisplayedSpectrum);
            timeline.SetSpectrogram(null, overview);
            timeline.IsSpectrumVisible = true;
            Assert.Null(timeline.DisplayedSpectrum);
            Assert.Same(overview, timeline.DisplayedSpectrumOverview);
        }
        finally
        {
            window.Close();
        }
    }

    private static ProjectDocument CreateDocument(int count)
    {
        var cues = Enumerable.Range(0, count).Select(index => new SubtitleLine
        {
            Start = new(index * 2), End = new(index * 2 + 1), Text = $"字幕 ABC {index}"
        }).ToArray();
        return new()
        {
            Subtitles = [.. cues], Layers = [.. cues.Select(cue => new ProjectLayer
            {
                SubtitleId = cue.Id, Kind = LayerKind.SUBTITLE, Start = cue.Start, End = cue.End,
                Tracks = [new(AnimationProperty.OPACITY, [new(MediaTime.Zero, 0.2), new(new(1), 0.8)])]
            })]
        };
    }

    private static void Capture(Control control)
    {
        using var bitmap = new RenderTargetBitmap(new((int)control.Bounds.Width, (int)control.Bounds.Height), new(96, 96));
        bitmap.Render(control);
    }
}
