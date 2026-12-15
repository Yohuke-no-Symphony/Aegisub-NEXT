using AegiNext.Export.Muxing;
using AegiNext.Export.Audio;
using System.Text.Json;
using AegiNext.Core.Projects;

namespace AegiNext.Export.Worker;

/// <summary>Execute the export protocol in the independent worker, hiding the native implementation and message details.</summary>
public static class ExportWorkerHost
{
    /// <summary>Processing a snapshot request, with the host providing project deserialization, and outputting progress as well as completion or error notifications.</summary>
    public static async Task<int> RunAsync(TextReader input, TextWriter output, TextWriter errors,
        Func<JsonElement, ProjectDocument> deserializeProject, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(deserializeProject);
        var writer = new ExportWorkerMessageWriter(output);
        try
        {
            var line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                throw new InvalidDataException("The export worker requires a snapshot request.");
            }

            var job = JsonSerializer.Deserialize<ExportWorkerJob>(line, ExportWire.Options)
                ?? throw new InvalidDataException("The export request is missing.");
            ExportWire.ValidateJob(job);
            writer.Operation = job.Operation;
            return await RunJobAsync(job, input, writer, errors, deserializeProject, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            writer.Send(new("error", Error: error.Message));
            await errors.WriteLineAsync(error.ToString()).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> RunJobAsync(ExportWorkerJob job, TextReader input, ExportWorkerMessageWriter writer,
        TextWriter errors, Func<JsonElement, ProjectDocument> deserializeProject, CancellationToken cancellationToken)
    {
        await using var cancellation = new ExportWorkerCancellation(input, cancellationToken);
        var token = cancellation.Token;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var document = deserializeProject(job.Project);
            var outputPath = Path.Combine(job.TemporaryDirectory, "output" + job.Extension);
            if (job.Operation == ExportWorkerOperation.AUDIO)
            {
                var audioRequest = new AudioExportRequest(document, job.ProjectDirectory, outputPath)
                {
                    Format = job.Audio!.Format,
                    Bitrate = job.Audio.Bitrate,
                    FfmpegPath = job.FfmpegPath
                };
                var audioProgress = new AudioExportWorkerProgress(writer);
                var receipt = await AudioExportProcessor.RunAsync(audioRequest, audioProgress, token).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                writer.Send(new("complete", Audio: receipt));
                return 0;
            }

            if (job.Operation == ExportWorkerOperation.SUBTITLE_MUX)
            {
                var muxRequest = new SubtitleMuxRequest(document, job.ProjectDirectory, outputPath) { FfmpegPath = job.FfmpegPath };
                var muxProgress = new SubtitleMuxWorkerProgress(writer);
                var receipt = await SubtitleMuxer.RunAsync(muxRequest, muxProgress, token).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                writer.Send(new("complete", SubtitleMux: receipt));
                return 0;
            }

            var video = job.Video!;
            var request = new VideoExportRequest(document, job.ProjectDirectory, outputPath)
            {
                Codec = video.Codec,
                Preset = video.Preset,
                Quality = video.Quality,
                AudioMode = video.AudioMode,
                AudioBitrate = video.AudioBitrate,
                FfmpegPath = job.FfmpegPath,
                EncodingMode = video.EncodingMode,
                VideoBitrate = video.VideoBitrate,
                DecodeMode = video.DecodeMode,
                RateControlMode = video.RateControlMode,
                FontFamilies = await ExportFontSnapshot.ReadAsync(job.FontFamilies, job.TemporaryDirectory, token).ConfigureAwait(false)
            };
            var progress = new ExportWorkerProgress(writer);
            var videoPath = Path.Combine(job.TemporaryDirectory, "video.nut");
            var audio = await ExportMuxer.PreflightAsync(request, token).ConfigureAwait(false);
            NativeVideoExportResult encoded;
            using (var session = NativeVideoExport.Run(request, videoPath, progress, token))
            {
                encoded = session.ReadResult(token);
                VideoExporter.ValidateCompletedGeometry(request, encoded.Encoder, encoded.OutputGeometry);
                VideoExporter.ValidateCompletedRateControl(request, encoded.RateControl);
                await ExportMuxer.RunAsync(request, session, audio, token).ConfigureAwait(false);
                encoded = session.ReadResult(token);
                VideoExporter.ValidateCompletedOutput(request, encoded.OutputColor);
                VideoExporter.ValidateCompletedGeometry(request, encoded.Encoder, encoded.OutputGeometry);
            }

            cancellation.ThrowIfCancellationRequested();
            writer.Send(new("complete", encoded.Frames, Encoder: encoded.Encoder, Decoder: encoded.Decoder,
                OutputColor: encoded.OutputColor, RateControl: encoded.RateControl, OutputGeometry: encoded.OutputGeometry));
            return 0;
        }
        catch (Exception error)
        {
            var failure = cancellation.Failure ?? error;
            writer.Send(new("error", Error: failure.Message));
            await errors.WriteLineAsync(failure.ToString()).ConfigureAwait(false);
            return 1;
        }
    }
}
