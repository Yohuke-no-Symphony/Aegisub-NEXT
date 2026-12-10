using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Koumori;
using AegiNext.Media.Probing;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerAnalysisEngine
{
    private static readonly TimeSpan timeout = TimeSpan.FromHours(24);

    internal static async Task<SpeakerAnalysisResult> AnalyzeAsync(SpeakerAnalysisRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resultId = Guid.NewGuid();
        var directory = Path.GetFullPath(Path.Combine(request.ScratchDirectory, "speaker-" + resultId.ToString("N")));
        Directory.CreateDirectory(directory);
        try
        {
            var sourcePath = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
            var ffmpeg = MediaToolchain.ResolveFfmpeg();
            await MediaToolchain.ValidateFfmpegAsync(ffmpeg, cancellationToken).ConfigureAwait(false);
            await McpMediaTools.WriteWavAsync(ffmpeg, request.MediaPath, request.AudioStreamIndex, request.MediaOrigin + request.Range.Start,
                request.Range.Duration, sourcePath, forRecognition: true, cancellationToken).ConfigureAwait(false);
            request.Progress?.Report(0.05);
            var input = Path.Combine(directory, "request.json");
            await File.WriteAllBytesAsync(input, JsonSerializer.SerializeToUtf8Bytes(new SpeakerInferenceRequest(request.Models, request.References,
                request.TargetRoleIds)), cancellationToken)
                .ConfigureAwait(false);
            var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "aegi-next.exe" : "aegi-next");
            var worker = await MediaToolProcess.RunAsync(executable, ["--speaker-analysis-worker", input], timeout, 65536, 262144,
                cancellationToken, directory).ConfigureAwait(false);
            if (worker.ExitCode != 0)
            {
                throw new InvalidOperationException($"Speaker analysis failed ({worker.ExitCode}). {worker.StandardError.Trim()}");
            }
            var outputPath = Path.Combine(directory, SpeakerInferenceWorker.OUTPUT);
            SpeakerInferenceOutput output;
            await using (var report = File.OpenRead(outputPath))
            {
                output = await JsonSerializer.DeserializeAsync<SpeakerInferenceOutput>(report, cancellationToken: cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidDataException("Missing speaker analysis result.");
            }
            File.Delete(input);
            File.Delete(outputPath);
            request.Progress?.Report(0.55);
            var original = new SpeakerWaveFile(sourcePath);
            var originUs = Microseconds(request.Range.Start);
            var results = new List<SpeakerAnalysisTurn>();
            var identity = request.KoumoriModelDirectory;
            var timingUnavailable = false;
            KoumoriAnalyzer? koumori = null;
            if (!string.IsNullOrWhiteSpace(identity))
            {
                try
                {
                    koumori = await KoumoriAnalyzer.LoadAsync(identity, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
                {
                    timingUnavailable = true;
                }
            }
            using (koumori)
            {
                var windows = output.Turns.GroupBy(turn => turn.Speaker)
                    .SelectMany(group => SpeakerRecognitionWindow.Group(group.OrderBy(turn => turn.StartSample))).ToArray();
                for (var i = 0; i < windows.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await SpeakerRecognitionWindow.AppendAsync(results, windows[i], original, directory, originUs,
                        request.Transcribe, koumori, timingUnavailable, cancellationToken, request.MaximumSnapMilliseconds).ConfigureAwait(false);
                    request.Progress?.Report(0.55 + (i + 1d) / windows.Length * 0.45);
                }
            }
            foreach (var stem in output.Turns.Select(turn => turn.StemFile).OfType<string>())
            {
                File.Delete(Path.Combine(directory, stem));
            }
            cancellationToken.ThrowIfCancellationRequested();
            var ordered = results.OrderBy(value => value.StartTimeUs).ThenBy(value => value.EndTimeUs).ThenBy(value => value.SpeakerId, StringComparer.Ordinal)
                .Select((value, index) => value with { Index = index }).ToArray();
            return new(resultId, originUs, Microseconds(request.Range.End), directory, output.Speakers, ordered);
        }
        catch
        {
            Directory.Delete(directory, recursive: true);
            throw;
        }
    }

    internal static long ToSample(long microseconds) =>
        new MediaTime(microseconds, 1_000_000).ToTimestamp(new(1, SpeakerWaveFile.SAMPLE_RATE), MediaTimeRounding.TO_EVEN).Value;

    private static long Microseconds(MediaTime time) => time.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
