using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Views;
using AegiNext.Media.Decoding;
using AegiNext.Media.Playback;
using AegiNext.Media.Probing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AegiNext.Preview.Benchmarks;

internal static class PlaybackCanvasBenchmark
{
    internal static void Run(string[] args)
    {
        if (OperatingSystem.IsWindows() && Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            Exception? error = null;
            var ui = new Thread(() =>
            {
                try
                {
                    Run(args);
                }
                catch (Exception failure)
                {
                    error = failure;
                }
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ui.Join();
            if (error is not null)
            {
                ExceptionDispatchInfo.Capture(error).Throw();
            }
            return;
        }
        if (args.Length is < 3 or > 6)
        {
            throw new ArgumentException("playback <media> <report.json> [LOW|STANDARD|HIGH|LOWEST] [seconds] [Auto|Software|Hardware]");
        }
        var source = Path.GetFullPath(args[1]);
        var report = Path.GetFullPath(args[2]);
        var quality = args.Length > 3 ? Enum.Parse<PreviewQuality>(args[3], true) : PreviewQuality.LOW;
        var seconds = args.Length > 4 ? int.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture) : 3;
        var decode = args.Length > 5 ? Enum.Parse<VideoDecodeMode>(args[5], true) : VideoDecodeMode.Auto;
        ArgumentOutOfRangeException.ThrowIfLessThan(seconds, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seconds, 120);
        var temporary = Directory.CreateTempSubdirectory("aeginext-playback-");
        var previous = Environment.GetEnvironmentVariable("AEGINEXT_PREFERENCES_DIRECTORY");
        try
        {
            Environment.SetEnvironmentVariable("AEGINEXT_PREFERENCES_DIRECTORY", temporary.FullName);
            File.WriteAllBytes(Path.Combine(temporary.FullName, "preferences.json"),
                WorkbenchPreferencesStore.Serialize(new() { AutoCheckUpdates = false, PreviewQuality = quality, PreviewDecodeMode = decode, Volume = 0 }));
            AegiNext.Desktop.Program.BuildAvaloniaApp().SetupWithoutStarting();
            using var finished = new CancellationTokenSource();
            Exception? failure = null;
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await Measure(source, report, quality, seconds);
                }
                catch (Exception error)
                {
                    failure = error;
                }
                finally
                {
                    finished.Cancel();
                }
            });
            Dispatcher.UIThread.MainLoop(finished.Token);
            if (failure is not null)
            {
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AEGINEXT_PREFERENCES_DIRECTORY", previous);
            temporary.Delete(true);
        }
    }

    private static async Task Measure(string source, string report, PreviewQuality quality, int seconds)
    {
        await using var window = new MainWindow { Width = 1280, Height = 800 };
        var session = window.Session;
        var controller = session.Controller;
        var canvas = window.Panels["preview"].FindControl<EffectCanvasControl>("EffectCanvas")!;
        window.Show();
        try
        {
            await window.OpenMediaAsync(source, true);
            var media = controller.MediaInfo ?? throw new InvalidDataException("Media did not open.", controller.Snapshot.Error ?? session.LastError);
            var start = media.Start ?? MediaTime.Zero;
            var duration = media.Duration ?? throw new InvalidDataException("Media has no duration.");
            if (duration <= new MediaTime(seconds + 2) || media.VideoStreamIndex is not { } stream)
            {
                throw new InvalidDataException("Playback needs a video longer than the measurement interval plus two seconds.");
            }
            var timeline = await new FfprobeVideoTimingProbe(new(MediaToolchain.ResolveFfprobe()))
                .ProbeAsync(source, stream, MediaTime.Zero);
            var bound = session.Editor.Snapshot;
            var first = start + new MediaTime(1);
            var end = first + new MediaTime(seconds);
            var expected = timeline.FrameTimes.Where(t => t >= first && t < end).ToHashSet();
            var results = new List<object>();
            foreach (var scenario in new[] { "empty", "static", "animated" })
            {
                session.Editor.Apply("Playback benchmark scene", _ => Scene(bound, scenario, duration));
                await session.SeekProjectTimeAsync(MediaTime.Zero);
                var samples = new PlaybackCanvasRecorder(controller, expected);
                session.PreviewUpdated += samples.RecordDelivery;
                canvas.FrameDrawn = samples.RecordDraw;
                try
                {
                    await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);
                    var timeout = Stopwatch.StartNew();
                    while (controller.Snapshot.Position < end + new MediaTime(1, 4))
                    {
                        var state = controller.Snapshot;
                        if (state.State != VideoPlaybackState.PLAYING || timeout.Elapsed.TotalSeconds > 3 * seconds + 15)
                        {
                            throw new InvalidOperationException($"Unexpected playback state {state.State} at {state.Position}.", state.Error ?? session.LastError);
                        }
                        await Task.Delay(25);
                    }
                    await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);
                }
                finally
                {
                    canvas.FrameDrawn = null;
                    session.PreviewUpdated -= samples.RecordDelivery;
                }
                var result = samples.Report(scenario);
                results.Add(result);
                Console.WriteLine($"{scenario}: {samples.DistinctDraws}/{expected.Count} source frames drawn");
            }
            var output = new
            {
                Source = source, media.VideoWidth, media.VideoHeight, media.FrameRate, Quality = quality.ToString(),
                Host = RuntimeInformation.OSDescription, Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                WindowWidth = window.Bounds.Width, WindowHeight = window.Bounds.Height, window.RenderScaling,
                CanvasWidth = canvas.Bounds.Width, CanvasHeight = canvas.Bounds.Height, Seconds = seconds,
                Start = first.ToString(), EndExclusive = end.ToString(), Decode = controller.Snapshot.DecodeSessionInfo,
                NativeDecoderFeatures = PlaybackCanvasPlatform.ReadDecoderFeatures(),
                CanvasMeasurement = "cpu = compositor marker after main-canvas bitmap draw; gpu = successful GPU canvas draw on compositor. Neither measures display scanout.",
                AudioMeasurement = "Audio-backed controller position at canvas observation minus source PTS; system/estimated clock quality recorded separately.",
                Scenes = results
            };
            await File.WriteAllTextAsync(report, JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            }));
        }
        finally
        {
            await window.CloseProjectFromMcpAsync(2, CancellationToken.None);
        }
    }

    private static ProjectDocument Scene(ProjectDocument media, string scenario, MediaTime duration)
    {
        if (scenario == "empty")
        {
            return media with { Subtitles = [], Layers = [] };
        }
        var cue = new SubtitleLine
        {
            End = duration, Text = "AegiNext playback timing", Style = new() { FontFamily = "Arial", FontSize = media.Height / 20d }
        };
        var layer = new ProjectLayer
        {
            TrackId = media.Tracks[0].Id, Kind = LayerKind.SUBTITLE, SubtitleId = cue.Id, End = cue.End,
            Tracks = scenario == "animated"
                ? [new(AnimationProperty.POSITION, [new(MediaTime.Zero, new ScenePoint(-100, 0)), new(duration, new ScenePoint(100, 0))])]
                : []
        };
        return media with { Subtitles = [cue], Layers = [layer] };
    }
}
