using AegiNext.Media.Processes;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Views;
using AegiNext.Desktop.Workspace;
using AegiNext.Media.Analysis;
using AegiNext.Media.Decoding;
using AegiNext.Media.Playback;
using AegiNext.Media.Preview;
using AegiNext.Media.Probing;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>When explicitly enabled, it collects performance data on native decoding and interactions with Headless timelines.</summary>
public sealed class TimelinePlaybackPerformanceTests
{
    private const int SUBTITLE_COUNT = 3000;
    private const int TRACK_COUNT = 12;
    private const int TIMING_SAMPLE_COUNT = 12;
    private static readonly JsonSerializerOptions jsonOptions = new() { WriteIndented = true };

    /// <summary>The ability to control optional sampling is available; no media is created or time benchmarks are calculated during standard tests.</summary>
    public static bool IsPerformanceMeasurementEnabled =>
        Environment.GetEnvironmentVariable("AEGINEXT_RUN_TIMELINE_PERFORMANCE_TESTS") == "1";

    /// <summary>Measure continuous playback, wheel event routing, and F8 entry points. Maintain assertions for native resource recycling and effective presentation intervals.</summary>
    [AvaloniaFact(SkipUnless = nameof(IsPerformanceMeasurementEnabled),
        Skip = "Requires AEGINEXT_RUN_TIMELINE_PERFORMANCE_TESTS=1 and an absolute AEGINEXT_TIMELINE_PERFORMANCE_OUTPUT JSON path.")]
    public async Task NativePlaybackWithTimelineScrollingAndTimingEntryProducesRepeatableMeasurements()
    {
        var reportPath = Environment.GetEnvironmentVariable("AEGINEXT_TIMELINE_PERFORMANCE_OUTPUT")
            ?? throw new InvalidOperationException("AEGINEXT_TIMELINE_PERFORMANCE_OUTPUT must name an absolute JSON path.");
        var compareSpectrum = Environment.GetEnvironmentVariable("AEGINEXT_TIMELINE_PERFORMANCE_SCENARIO") == "spectrum";
        Assert.True(Path.IsPathFullyQualified(reportPath));
        using var environment = new UiTestEnvironment();
        using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        var mediaPath = await CreateMediaAsync(environment.DirectoryPath);
        var document = CreateDocument();
        var projectPath = Path.Combine(environment.DirectoryPath, "timeline-performance.aeginext");
        await ProjectStore.SaveAsync(document, projectPath, TestContext.Current.CancellationToken);
        var initialResources = ReadResources();
        var dispatches = new ConcurrentQueue<(string Phase, long Timestamp, double Milliseconds)>();
        var pendingDispatches = new ConcurrentQueue<Action>();
        var presentations = new ConcurrentQueue<(string Phase, long Timestamp, VideoPreviewSnapshot Snapshot)>();
        var currentPhase = "Opening";
        var phaseReports = new List<object>();
        var timingDispatchMilliseconds = new List<double>();
        var timingCompletionMilliseconds = new List<double>();
        var timingRenderMilliseconds = new List<double>();
        var timingDispatchAllocatedBytes = new List<long>();
        var exitMilliseconds = new List<double>();
        bool? playbackFollowEnabledAfterScroll = null;
        object? playingTimingEntry = null;
        object? spectrumFixture = null;
        VideoFrameNavigator? navigator = null;
        VideoPreviewController? controller = null;
        VideoPreviewSnapshot? endingSnapshot = null;
        VideoDecodeSessionInfo? endingDecoder = null;
        string? failure = null;
        MainWindow? window = null;
        SubtitleTimelineControl? timeline = null;
        await using var session = new WorkbenchSession(new StartupTestDialogService(),
            present =>
            {
                controller = new(VideoPreviewProbe.ProbeAsync,
                    (path, index, clock, options) => new(token =>
                    {
                        navigator = VideoFrameNavigator.Open(path, index, options, token);
                        return navigator;
                    }, TimeProvider.System, externalPosition: clock),
                    () => new SdrVideoConverter(new(1920, 1080)),
                    DispatchMeasuredAsync, update =>
                    {
                        present(update);
                        if (update.Frame is not null)
                        {
                            presentations.Enqueue((Volatile.Read(ref currentPhase), Stopwatch.GetTimestamp(), update.Snapshot));
                        }
                    }, audioFactory: null);
                return controller;
            }, dispatch: DispatchMeasuredAsync, preferencesStore: new(environment.DirectoryPath), initialPreferences: new()
            {
                Language = "en-US",
                Projects = new()
                {
                    WorkspaceRoot = environment.DirectoryPath, AutoSaveEnabled = false, BackupEnabled = false
                }
            });
        try
        {
            await PumpUntilCompletedAsync(session.Styles.Completion);
            var openingProject = session.OpenProjectAsync(projectPath);
            await PumpUntilCompletedAsync(openingProject);
            Assert.Equal(ProjectOpenStatus.OPENED, openingProject.Result.Status);
            window = new(session) { Width = 1440, Height = 900 };
            window.Show();
            PulseWindow(window);
            timeline = UiTestActions.Find<SubtitleTimelineControl>(window, "Timeline");
            session.ViewModel.Timeline.PixelsPerSecond = 160;
            await PumpUntilCompletedAsync(window.OpenMediaAsync(mediaPath, true));
            await WaitUntilAsync(() => controller!.Snapshot.PresentedFrameTime is not null, TimeSpan.FromSeconds(15), PumpUi);
            await PumpUntilCompletedAsync(session.WaitForProjectIdleAsync());
            Assert.True(session.SelectTrack(document.Tracks[0].Id));
            Assert.True(timeline.Focus());
            PulseWindow(window);
            var point = timeline.TranslatePoint(new(timeline.HeaderWidth + 100, timeline.RulerHeight + 25), window)!.Value;
            Assert.Same(timeline, window.InputHitTest(point));
            if (compareSpectrum)
            {
                await MeasureSpectrumComparisonAsync();
                Assert.Null(controller!.Snapshot.Error);
                Assert.Null(session.LastError);
                return;
            }
            await PumpUntilCompletedAsync(controller!.PlayAsync());
            await Task.Delay(300, TestContext.Current.CancellationToken);
            await MeasurePlaybackPhaseAsync("PlayingStationary", false);
            await MeasurePlaybackPhaseAsync("PlayingScroll", true);
            playbackFollowEnabledAfterScroll = session.ViewModel.Timeline.IsPlaybackFollowEnabled;
            await MeasurePlaybackPhaseAsync("PlayingZoom", false, true);

            var model = session.ViewModel.Timeline;
            var navigationDocument = session.DocumentSnapshot;
            var spectrum = new SpectrogramData(2048, 128, MediaTime.Zero, new(30, 2048),
                [.. Enumerable.Range(0, 2048 * 128).Select(index => (byte)(index % 256))]);
            var waveform = new WaveformData(new(MediaTime.Zero, 1024, 2048),
                [.. Enumerable.Range(0, 2048).SelectMany(index => new[] { -0.2f - index % 5 * 0.1f, 0.3f + index % 7 * 0.1f })]);
            model.AudioDuration = new(30);
            model.Spectrogram = spectrum;
            model.Waveform = waveform;
            session.SelectCue(document.Subtitles[0].Id);
            Assert.Equal(document.Subtitles[0].Id, session.SelectedCueId);
            foreach (var scaling in new[] { 1d, 2d })
            {
                window.SetRenderScaling(scaling);
                model.Viewport = timeline.Viewport with { StartSeconds = 0, PixelsPerSecond = 160 };
                PulseWindow(window);
                point = timeline.TranslatePoint(new(timeline.HeaderWidth + 100, timeline.RulerHeight + 25), window)!.Value;
                Assert.Same(timeline, window.InputHitTest(point));
                await MeasurePlaybackPhaseAsync($"PlayingSelectedScrollWithAudioGraphs{scaling:0}x", true, oscillate: true);
                await MeasurePlaybackPhaseAsync($"PlayingSelectedZoomWithAudioGraphs{scaling:0}x", false, true);
                Assert.True(timeline.ViewStart + timeline.VisibleDuration < 30);
                Assert.Same(navigationDocument, session.DocumentSnapshot);
                Assert.Same(spectrum, model.Spectrogram);
                Assert.Same(waveform, model.Waveform);
                Assert.Equal(new MediaTime(30), model.AudioDuration);
                Assert.True(timeline.IsSpectrumVisible);
                Assert.True(timeline.IsWaveformVisible);
            }
            window.SetRenderScaling(1);
            Assert.True(session.SelectTrack(document.Tracks[0].Id));

            await PumpUntilCompletedAsync(controller.PauseAsync());
            using (var pausedTarget = CreateTimelineTarget(window, timeline))
            {
                Render(window, timeline, pausedTarget);
                Volatile.Write(ref currentPhase, "TimingEntryPaused");
                for (var index = 0; index <= TIMING_SAMPLE_COUNT; index++)
                {
                    await PumpUntilCompletedAsync(controller.SeekAsync(new MediaTime(4 + index, 4)));
                    session.Tick();
                    Render(window, timeline, pausedTarget);
                    await Task.Delay(25, TestContext.Current.CancellationToken);
                    Assert.Equal(VideoPlaybackState.PAUSED, controller.Snapshot.State);
                    await MeasureTimingEntryAsync(index > 0, false, pausedTarget);
                }
            }
            await PumpUntilCompletedAsync(controller.SeekAsync(new(1)));
            await PumpUntilCompletedAsync(controller.PlayAsync());
            await Task.Delay(80, TestContext.Current.CancellationToken);
            using (var playingTarget = CreateTimelineTarget(window, timeline))
            {
                Render(window, timeline, playingTarget);
                Volatile.Write(ref currentPhase, "TimingEntryPlaying");
                playingTimingEntry = await MeasureTimingEntryAsync(false, true, playingTarget);
            }
            await PumpUntilCompletedAsync(controller.PauseAsync());
            session.InvalidateTimingSession();
            endingSnapshot = controller.Snapshot;
            endingDecoder = navigator?.SessionInfo;
            Assert.Null(endingSnapshot.Error);
            Assert.Null(session.LastError);
            Assert.Equal(SUBTITLE_COUNT + TIMING_SAMPLE_COUNT + 2, session.DocumentSnapshot.Subtitles.Length);
            Assert.All(presentations, sample =>
            {
                Assert.True(sample.Snapshot.PresentedFrameTime <= sample.Snapshot.PresentedAtPosition);
                Assert.True(sample.Snapshot.PresentedAtPosition < sample.Snapshot.PresentedFrameEnd);
            });

            async Task MeasureSpectrumComparisonAsync()
            {
                var comparisonModel = session.ViewModel.Timeline;
                window.SetRenderScaling(2);
                var initialViewport = timeline.Viewport with { StartSeconds = 3, PixelsPerSecond = 160 };
                var request = WaveformViewportPlanner.Create(initialViewport, window.RenderScaling, new(30))!.Analysis;
                var recipe = new AudioAnalysisRecipe();
                var columnDuration = new MediaTime(recipe.HopSize, recipe.SpectrumSampleRate);
                var columnTimeBase = new MediaTimeBase(recipe.HopSize, recipe.SpectrumSampleRate);
                var columns = (int)request.Duration.ToTimestamp(columnTimeBase, MediaTimeRounding.CEILING).Value;
                var levels = new byte[columns * recipe.FrequencyBins];
                var overviewColumns = (int)new MediaTime(30).ToTimestamp(columnTimeBase, MediaTimeRounding.CEILING).Value;
                var overviewLevels = new byte[overviewColumns * recipe.FrequencyBins];
                new Random(54).NextBytes(overviewLevels);
                var overview = new SpectrogramData(overviewColumns, recipe.FrequencyBins, MediaTime.Zero, columnDuration, overviewLevels);
                var windows = new SpectrogramData[10];
                for (var index = 0; index < windows.Length; index++)
                {
                    new Random(55 + index).NextBytes(levels);
                    windows[index] = new(columns, recipe.FrequencyBins, request.Start + columnDuration * index, columnDuration, levels);
                }
                comparisonModel.AudioDuration = new(30);
                comparisonModel.Waveform = new(new(MediaTime.Zero, 1024, 2048),
                    [.. Enumerable.Range(0, 2048).SelectMany(index => new[] { -0.2f - index % 5 * 0.1f, 0.3f + index % 7 * 0.1f })]);
                comparisonModel.IsWaveformVisible = true;
                session.SelectCue(document.Subtitles[0].Id);
                spectrumFixture = new
                {
                    DetailColumns = columns, OverviewColumns = overviewColumns, Rows = recipe.FrequencyBins, RenderScaling = 2,
                    Description = "Precomputed analysis windows sized by the actual viewport planner on the default FFT hop grid, " +
                        "published through the timeline panel view model over a stable full-duration overview. " +
                        "Warm steady-state alternates horizontal wheel direction every 20 events. Loading keeps the viewport stationary, " +
                        "with nine local results scheduled 250 ms apart. Hidden skips publication as the real coordinator does. " +
                        "Identical playback seek, waveform, project and initial viewport in forward and reverse order. Excludes FFT and disk reads."
                };
                (bool Visible, bool Loading)[] scenarios = [(false, false), (true, false), (false, true), (true, true)];
                for (var pass = 0; pass < 2; pass++)
                {
                    foreach (var (visible, loading) in pass == 0 ? scenarios : scenarios.Reverse())
                    {
                        Volatile.Write(ref currentPhase, "SpectrumWarmup");
                        await PumpUntilCompletedAsync(controller!.SeekAsync(new(4)));
                        comparisonModel.IsSpectrumVisible = visible;
                        comparisonModel.SpectrogramOverview = visible ? overview : null;
                        comparisonModel.Spectrogram = visible ? windows[0] : null;
                        comparisonModel.Viewport = initialViewport;
                        await timeline.SpectrumDrawingCompletion;
                        if (visible)
                        {
                            Assert.Same(windows[0], timeline.DisplayedSpectrum);
                            Assert.Same(overview, timeline.DisplayedSpectrumOverview);
                        }
                        PulseWindow(window);
                        point = timeline.TranslatePoint(new(timeline.HeaderWidth + 100, timeline.RulerHeight + 25), window)!.Value;
                        Assert.Same(timeline, window.InputHitTest(point));
                        await PumpUntilCompletedAsync(controller.PlayAsync());
                        comparisonModel.SuspendPlaybackFollow();
                        var warmup = Stopwatch.GetTimestamp();
                        await WaitUntilAsync(() => Stopwatch.GetElapsedTime(warmup).TotalMilliseconds >= 350, TimeSpan.FromSeconds(5), PumpUi);
                        await MeasurePlaybackPhaseAsync($"Spectrum{(visible ? "On" : "Off")}{(loading ? "Loading" : "Scroll")}Pass{pass + 1}",
                            !loading, oscillate: true, publications: loading ? windows : null);
                        await PumpUntilCompletedAsync(controller.PauseAsync());
                        await timeline.SpectrumDrawingCompletion;
                        if (visible && loading)
                        {
                            Assert.Same(windows[^1], timeline.DisplayedSpectrum);
                        }
                    }
                }
            }

            async Task MeasurePlaybackPhaseAsync(string phase, bool scroll, bool zoom = false, bool oscillate = false,
                SpectrogramData[]? publications = null)
            {
                using var target = CreateTimelineTarget(window, timeline);
                Render(window, timeline, target);
                PumpUi();
                Volatile.Write(ref currentPhase, phase);
                var beforeDiagnostics = controller.PipelineDiagnostics;
                var wheelMilliseconds = new List<double>();
                var inputToViewportDrawMilliseconds = new List<double>();
                var renderMilliseconds = new List<double>();
                var headlessRenderMilliseconds = new List<double>();
                var timelineRasterMilliseconds = new List<double>();
                var refreshMilliseconds = new List<double>();
                var dispatchMilliseconds = new List<double>();
                var wheelAllocatedBytes = new List<long>();
                var refreshAllocatedBytes = new List<long>();
                var uiAllocatedBytes = new List<long>();
                var uiWorkMilliseconds = new List<double>();
                var publicationMilliseconds = new List<double>();
                var publicationAllocatedBytes = new List<long>();
                var publicationToRenderMilliseconds = new List<double>();
                var publishedIndex = 0;
                long? pendingPublication = null;
                var initialBitmaps = timeline.SpectrumBitmapBuildCount;
                var phaseSeconds = compareSpectrum ? 3 : 2;
                var started = Stopwatch.GetTimestamp();
                var processAllocatedBefore = GC.GetTotalAllocatedBytes(true);
                var iteration = 0;
                while (Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(phaseSeconds))
                {
                    var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    var dispatchStarted = Stopwatch.GetTimestamp();
                    PumpUi();
                    dispatchMilliseconds.Add(Stopwatch.GetElapsedTime(dispatchStarted).TotalMilliseconds);
                    if (publications is not null)
                    {
                        var due = Math.Min((int)(Stopwatch.GetElapsedTime(started).TotalMilliseconds / 250), publications.Length - 1);
                        if (due > publishedIndex)
                        {
                            publishedIndex = due;
                            if (timeline.IsSpectrumVisible)
                            {
                                var allocated = GC.GetAllocatedBytesForCurrentThread();
                                var publicationStarted = Stopwatch.GetTimestamp();
                                session.ViewModel.Timeline.Spectrogram = publications[due];
                                publicationMilliseconds.Add(Stopwatch.GetElapsedTime(publicationStarted).TotalMilliseconds);
                                publicationAllocatedBytes.Add(GC.GetAllocatedBytesForCurrentThread() - allocated);
                                pendingPublication = publicationStarted;
                            }
                        }
                    }
                    long? inputStarted = null;
                    var targetViewport = timeline.Viewport;
                    if (scroll || zoom)
                    {
                        var wheelAllocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                        var wheelStarted = Stopwatch.GetTimestamp();
                        var horizontalDelta = oscillate && iteration % 40 >= 20 ? 1 : -1;
                        var verticalDelta = !oscillate && iteration % 5 == 0 ? (iteration % 60 < 30 ? -1 : 1) : 0;
                        var wheel = new PointerWheelEventArgs(timeline, pointer, window, point,
                            (ulong)Stopwatch.GetElapsedTime(started).TotalMilliseconds, new(),
                            zoom ? KeyModifiers.Control : KeyModifiers.None,
                            zoom ? new Vector(0, iteration % 24 < 12 ? 1 : -1) : new Vector(horizontalDelta, verticalDelta));
                        timeline.RaiseEvent(wheel);
                        wheelMilliseconds.Add(Stopwatch.GetElapsedTime(wheelStarted).TotalMilliseconds);
                        wheelAllocatedBytes.Add(GC.GetAllocatedBytesForCurrentThread() - wheelAllocatedBefore);
                        if (targetViewport != timeline.Viewport)
                        {
                            inputStarted = wheelStarted;
                            targetViewport = timeline.Viewport;
                        }
                        Assert.True(wheel.Handled);
                    }
                    var refreshStarted = Stopwatch.GetTimestamp();
                    var refreshAllocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    session.TickPlaybackClock();
                    refreshMilliseconds.Add(Stopwatch.GetElapsedTime(refreshStarted).TotalMilliseconds);
                    refreshAllocatedBytes.Add(GC.GetAllocatedBytesForCurrentThread() - refreshAllocatedBefore);
                    var renderStarted = Stopwatch.GetTimestamp();
                    var render = Render(window, timeline, target);
                    renderMilliseconds.Add(Stopwatch.GetElapsedTime(renderStarted).TotalMilliseconds);
                    if (pendingPublication is { } publication && ReferenceEquals(publications![publishedIndex], timeline.DisplayedSpectrum))
                    {
                        publicationToRenderMilliseconds.Add(Stopwatch.GetElapsedTime(publication).TotalMilliseconds);
                        pendingPublication = null;
                    }
                    if (inputStarted is { } input)
                    {
                        inputToViewportDrawMilliseconds.Add(Stopwatch.GetElapsedTime(input).TotalMilliseconds);
                        Assert.Equal(targetViewport, timeline.Viewport);
                    }
                    headlessRenderMilliseconds.Add(render.HeadlessMilliseconds);
                    timelineRasterMilliseconds.Add(render.TimelineMilliseconds);
                    uiAllocatedBytes.Add(GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
                    if (compareSpectrum)
                    {
                        uiWorkMilliseconds.Add(Stopwatch.GetElapsedTime(dispatchStarted).TotalMilliseconds);
                    }
                    iteration++;
                    var remaining = TimeSpan.FromMilliseconds(iteration * 1000d / 60) - Stopwatch.GetElapsedTime(started);
                    if (remaining > TimeSpan.Zero)
                    {
                        await Task.Delay(remaining, TestContext.Current.CancellationToken);
                    }
                    else if (compareSpectrum)
                    {
                        await Task.Delay(1, TestContext.Current.CancellationToken);
                    }
                }
                var ended = Stopwatch.GetTimestamp();
                var elapsed = Stopwatch.GetElapsedTime(started, ended).TotalSeconds;
                var afterDiagnostics = controller.PipelineDiagnostics;
                var playing = presentations.Where(sample => sample.Phase == phase &&
                    sample.Timestamp >= started && sample.Timestamp <= ended &&
                    sample.Snapshot.State == VideoPlaybackState.PLAYING).ToArray();
                var intervals = playing.Zip(playing.Skip(1), (first, second) =>
                    Stopwatch.GetElapsedTime(first.Timestamp, second.Timestamp).TotalMilliseconds).ToArray();
                phaseReports.Add(new
                {
                    Phase = phase,
                    Seconds = elapsed,
                    UiIterations = iteration,
                    WheelEvents = wheelMilliseconds.Count,
                    PresentedFrames = playing.Length,
                    PresentedFramesPerSecond = playing.Length / elapsed,
                    ExpiredBeforeDispatch = ReadCounter(afterDiagnostics, "ExpiredBeforeDispatch") - ReadCounter(beforeDiagnostics, "ExpiredBeforeDispatch"),
                    ExpiredInCallback = ReadCounter(afterDiagnostics, "ExpiredInCallback") - ReadCounter(beforeDiagnostics, "ExpiredInCallback"),
                    ProcessAllocatedBytes = GC.GetTotalAllocatedBytes(true) - processAllocatedBefore,
                    UiThreadAllocatedBytes = uiAllocatedBytes.Sum(),
                    WheelAllocatedBytes = wheelAllocatedBytes.Sum(),
                    SessionRefreshAllocatedBytes = refreshAllocatedBytes.Sum(),
                    WheelDispatch = Summarize(wheelMilliseconds),
                    InputToViewportDraw = Summarize(inputToViewportDrawMilliseconds),
                    SessionRefresh = Summarize(refreshMilliseconds),
                    DispatchPump = Summarize(dispatchMilliseconds),
                    RenderTick = Summarize(renderMilliseconds),
                    HeadlessRenderTick = Summarize(headlessRenderMilliseconds),
                    TimelineRaster = Summarize(timelineRasterMilliseconds),
                    UiQueue = Summarize(dispatches.Where(sample => sample.Phase == phase &&
                        sample.Timestamp >= started && sample.Timestamp <= ended).Select(sample => sample.Milliseconds)),
                    PresentedFrameInterval = Summarize(intervals),
                    PresentedIntervalsOverTwoFramesPercent = intervals.Length == 0 ? (double?)null
                        : 100d * intervals.Count(interval => interval > 1000d / 30) / intervals.Length,
                    SpectrumComparison = compareSpectrum ? new
                    {
                        UiWork = Summarize(uiWorkMilliseconds),
                        UiBytesPerIteration = uiAllocatedBytes.Average(),
                        PresentedIntervalsOverTwoFrames = intervals.Count(interval => interval > 1000d / 30),
                        PresentedIntervals = intervals.Length,
                        LastScheduledIndex = publishedIndex,
                        SpectrumBitmapBuilds = timeline.SpectrumBitmapBuildCount - initialBitmaps,
                        ViewModelPublication = Summarize(publicationMilliseconds),
                        ViewModelPublicationBytes = publicationAllocatedBytes.Sum(),
                        PublicationToTimelineDraw = Summarize(publicationToRenderMilliseconds)
                    } : null,
                    PipelineBefore = beforeDiagnostics,
                    PipelineAfter = afterDiagnostics
                });
                Assert.Equal(VideoPlaybackState.PLAYING, controller.Snapshot.State);
                Assert.True(playing.Length >= 10, $"{phase} only presented {playing.Length} frames in {elapsed:F2} seconds. {afterDiagnostics}");
            }

            async Task<object> MeasureTimingEntryAsync(bool record, bool playing, RenderTargetBitmap target)
            {
                await PumpUntilCompletedAsync(session.WaitForProjectIdleAsync());
                var subtitleCount = session.DocumentSnapshot.Subtitles.Length;
                Assert.True(window.GetCommand(WorkbenchCommand.TIMING_ENTER).CanExecute(null));
                var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var started = Stopwatch.GetTimestamp();
                UiTestActions.Press(window, Key.F8);
                var keyElapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var keyAllocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                await WaitUntilAsync(() => session.DocumentSnapshot.Subtitles.Length == subtitleCount + 1,
                    TimeSpan.FromSeconds(10), PumpUi);
                await PumpUntilCompletedAsync(session.WaitForProjectIdleAsync());
                var completionElapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var renderStarted = Stopwatch.GetTimestamp();
                Render(window, timeline, target);
                var renderElapsed = Stopwatch.GetElapsedTime(renderStarted).TotalMilliseconds;
                var stateAfterEntry = controller.Snapshot.State;
                var positionAfterEntry = controller.Snapshot.Position;
                var canExit = window.GetCommand(WorkbenchCommand.TIMING_EXIT).CanExecute(null);
                if (!playing)
                {
                    Assert.True(canExit);
                }
                double? exitElapsed = null;
                if (canExit)
                {
                    var exitStarted = Stopwatch.GetTimestamp();
                    UiTestActions.Press(window, Key.F9);
                    await PumpUntilCompletedAsync(session.WaitForProjectIdleAsync());
                    exitElapsed = Stopwatch.GetElapsedTime(exitStarted).TotalMilliseconds;
                }
                if (record)
                {
                    timingDispatchMilliseconds.Add(keyElapsed);
                    timingCompletionMilliseconds.Add(completionElapsed);
                    timingRenderMilliseconds.Add(renderElapsed);
                    timingDispatchAllocatedBytes.Add(keyAllocated);
                    exitMilliseconds.Add(exitElapsed!.Value);
                }
                return new
                {
                    PlaybackStateBeforeEntry = playing ? "PLAYING" : "PAUSED",
                    KeyDispatchMilliseconds = keyElapsed,
                    TransactionCompletionMilliseconds = completionElapsed,
                    FirstRenderTickAfterCompletionMilliseconds = renderElapsed,
                    KeyDispatchAllocatedBytes = keyAllocated,
                    PlaybackStateAfterEntry = stateAfterEntry.ToString(),
                    PositionAfterEntry = positionAfterEntry.ToString(),
                    TimingExitAvailable = canExit,
                    TimingExitMilliseconds = exitElapsed
                };
            }
        }
        catch (Exception error)
        {
            failure = error.ToString();
            throw;
        }
        finally
        {
            if (controller is not null)
            {
                endingSnapshot ??= controller.Snapshot;
                endingDecoder ??= navigator?.SessionInfo;
                await PumpUntilCompletedAsync(controller.CloseAsync());
            }
            if (window is not null)
            {
                window.Close();
                await WaitUntilAsync(() => !window.IsVisible, TimeSpan.FromSeconds(10), PumpUi);
                await PumpUntilCompletedAsync(window.DisposeAsync().AsTask());
                Assert.False(window.IsVisible);
            }
            var finalResources = ReadResources();
            var report = new
            {
                RecordedAtUtc = DateTimeOffset.UtcNow,
                RuntimeIdentifier = RuntimeInformation.RuntimeIdentifier,
                OperatingSystem = RuntimeInformation.OSDescription,
                Configuration = "Run the same harness in Release before and after the change.",
                MeasurementBoundary = "Real FFmpeg/native decoder and SDR converter, system playback clock, actual MainWindow with hit-tested timeline and routed PointerWheelEventArgs. Each playback or timing phase allocates one full-viewport RenderTargetBitmap at the current physical pixel dimensions and draws a warmup frame with the window scale applied explicitly before measurement. Each measured timeline raster includes creating a drawing context, clearing that same target to transparent, drawing the timeline and its overlay children, and disposing the drawing context. Target allocation, warmup and release are outside the measured interval. A Headless render pulse is also recorded, but is not guaranteed to compose the whole window without a dispatcher drain. Measured playback loops do not use Headless MouseWheel, whose pre/post input pumps repeatedly drain dispatcher jobs and render the whole window. Controller and workspace callbacks use a test-owned queue drained on the real UI thread, bounded to queue.Count captured at each pump entry. Setup and F8/F9 measurements use Headless helpers. This is a manually pumped Headless bridge, not macOS DispatcherPriority.Render scheduling. Does not measure physical touchpad, OS window compositor, complete window rendering or native display refresh. Subtitle scene composition is not included in the injected SDR converter.",
                Fixture = new { Codec = "h264", Width = 1920, Height = 1080, FramesPerSecond = 60, DurationSeconds = 30, AudioStreams = 0 },
                AudioGraphFixture = "Selected navigation phases use synthetic 2048-bucket waveform and 2048x128 spectrogram data over the visible media range, at 1x and 2x render scaling. These measure audio graph drawing, not PCM decoding or FFT analysis.",
                SpectrumComparisonFixture = spectrumFixture,
                Project = new { SubtitleCount = SUBTITLE_COUNT, TrackCount = TRACK_COUNT, WindowWidth = 1440, WindowHeight = 900, TimelinePixelsPerSecond = 160 },
                NativeBackend = endingDecoder,
                PlaybackPhases = phaseReports,
                PlaybackFollowEnabledAfterScroll = playbackFollowEnabledAfterScroll,
                TimingEntry = new
                {
                    PlaybackState = "PAUSED",
                    SamplePreparation = "Pause, seek to 1 + sampleIndex / 4 seconds and settle outside the measured interval.",
                    WarmupSamples = 1,
                    Samples = timingDispatchMilliseconds.Count,
                    KeyDispatch = Summarize(timingDispatchMilliseconds),
                    TransactionCompletion = Summarize(timingCompletionMilliseconds),
                    FirstRenderTickAfterCompletion = Summarize(timingRenderMilliseconds),
                    KeyDispatchAllocatedBytes = timingDispatchAllocatedBytes,
                    TimingExit = Summarize(exitMilliseconds)
                },
                PlayingTimingEntry = playingTimingEntry,
                EndingState = endingSnapshot?.State.ToString(),
                EndingPosition = endingSnapshot?.Position.ToString(),
                NativeResourcesBefore = initialResources,
                NativeResourcesAfter = finalResources,
                Failure = failure
            };
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize((object)report, jsonOptions), TestContext.Current.CancellationToken);
            Assert.Equal(initialResources, finalResources);
        }

        void PumpUi()
        {
            Assert.True(Dispatcher.UIThread.CheckAccess());
            var count = pendingDispatches.Count;
            for (var index = 0; index < count && pendingDispatches.TryDequeue(out var callback); index++)
            {
                callback();
            }
        }

        async Task DispatchMeasuredAsync(Action action, CancellationToken token)
        {
            var phase = Volatile.Read(ref currentPhase);
            var started = Stopwatch.GetTimestamp();
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pendingDispatches.Enqueue(() =>
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    Assert.True(Dispatcher.UIThread.CheckAccess());
                    dispatches.Enqueue((phase, Stopwatch.GetTimestamp(),
                        Stopwatch.GetElapsedTime(started).TotalMilliseconds));
                    action();
                    completion.TrySetResult();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    completion.TrySetCanceled(token);
                }
                catch (Exception error)
                {
                    completion.TrySetException(error);
                }
            });
            await completion.Task.WaitAsync(token);
        }

        async Task PumpUntilCompletedAsync(Task task)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            cancellation.CancelAfter(TimeSpan.FromSeconds(30));
            while (!task.IsCompleted)
            {
                PumpUi();
                await Task.Delay(1, cancellation.Token);
            }
            await task;
        }
    }

    private static ProjectDocument CreateDocument()
    {
        var tracks = Enumerable.Range(0, TRACK_COUNT).Select(index => new ProjectTrack
        {
            Id = index == 0 ? ProjectTrack.DEFAULT_TRACK_ID : Guid.NewGuid(),
            Name = index == 0 ? "Timing samples" : $"Track {index:00}"
        }).ToImmutableArray();
        var subtitles = Enumerable.Range(0, SUBTITLE_COUNT).Select(index => new SubtitleLine
        {
            Start = new(index / (TRACK_COUNT - 1) * 6),
            End = new(index / (TRACK_COUNT - 1) * 6 + 3),
            Text = $"字幕 {index:0000} ABC 123"
        }).ToImmutableArray();
        return new()
        {
            Name = "Timeline playback performance",
            FrameRate = new(60, 1),
            Tracks = tracks,
            Subtitles = subtitles,
            Layers = subtitles.Select((line, index) => new ProjectLayer
            {
                TrackId = tracks[index % (TRACK_COUNT - 1) + 1].Id, Id = line.Id, SubtitleId = line.Id, Kind = LayerKind.SUBTITLE, Start = line.Start, End = line.End
            }).ToImmutableArray()
        };
    }

    private static async Task<string> CreateMediaAsync(string directory)
    {
        var path = Path.Combine(directory, "1080p60-bt709.mp4");
        var arguments = new[]
        {
            "-v", "error", "-nostdin", "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=60", "-an",
            "-frames:v", "1800", "-c:v", "libx264", "-profile:v", "high", "-preset", "ultrafast", "-crf", "18",
            "-threads", "1", "-g", "120", "-bf", "2", "-pix_fmt", "yuv420p",
            "-vf", "setsar=1/1,setparams=range=limited:color_primaries=bt709:color_trc=bt709:colorspace=bt709",
            "-color_range", "tv", "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
            "-video_track_timescale", "60000", "-y", path
        };
        var result = await MediaToolProcess.RunAsync(MediaToolchain.ResolveFfmpeg(), arguments,
            TimeSpan.FromSeconds(60), 1024 * 1024, 1024 * 1024, TestContext.Current.CancellationToken);
        Assert.True(result.ExitCode == 0, result.StandardError);
        return path;
    }

    private static RenderTargetBitmap CreateTimelineTarget(MainWindow window, SubtitleTimelineControl timeline)
    {
        window.UpdateLayout();
        var scaling = window.RenderScaling;
        return new(new((int)Math.Ceiling(timeline.Bounds.Width * scaling), (int)Math.Ceiling(timeline.Bounds.Height * scaling)));
    }

    private static double PulseWindow(MainWindow window)
    {
        window.UpdateLayout();
        var started = Stopwatch.GetTimestamp();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private static (double HeadlessMilliseconds, double TimelineMilliseconds) Render(MainWindow window,
        SubtitleTimelineControl timeline, RenderTargetBitmap target)
    {
        var headlessMilliseconds = PulseWindow(window);
        var timelineStarted = Stopwatch.GetTimestamp();
        using (var drawing = target.CreateDrawingContext(clear: true))
        {
            using var scale = drawing.PushTransform(Matrix.CreateScale(window.RenderScaling, window.RenderScaling));
            timeline.Render(drawing);
            foreach (var overlay in timeline.GetVisualChildren())
            {
                overlay.Render(drawing);
            }
        }
        return (headlessMilliseconds, Stopwatch.GetElapsedTime(timelineStarted).TotalMilliseconds);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout, Action pump)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancellation.CancelAfter(timeout);
        while (!predicate())
        {
            pump();
            await Task.Delay(1, cancellation.Token);
        }
    }

    private static Dictionary<string, uint> ReadResources()
    {
        return new()
        {
            ["Decoders"] = FfmpegVideoDecoder.GetLiveDecoderCount(),
            ["Frames"] = FfmpegVideoDecoder.GetLiveFrameCount(),
            ["Converters"] = SdrVideoConverter.LiveConverterCount
        };
    }

    private static long ReadCounter(string diagnostics, string name)
    {
        var match = Regex.Match(diagnostics, $"(?:^|; ){Regex.Escape(name)}=([0-9]+)(?:;|$)");
        Assert.True(match.Success, $"Missing {name} in {diagnostics}");
        return long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static object Summarize(IEnumerable<double> values)
    {
        var ordered = values.Order().ToArray();
        return new
        {
            Samples = ordered.Length,
            P50Milliseconds = ordered.Length == 0 ? (double?)null : ordered[(int)Math.Ceiling(ordered.Length * 0.5) - 1],
            P95Milliseconds = ordered.Length == 0 ? (double?)null : ordered[(int)Math.Ceiling(ordered.Length * 0.95) - 1],
            MaximumMilliseconds = ordered.Length == 0 ? (double?)null : ordered[^1]
        };
    }
}
