using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Export.Worker;

namespace AegiNext.Export;

/// <summary>Export a single track through the independent worker, and after verification, commit the output file.</summary>
public sealed class AudioExporter
{
    /// <summary>Export the complete source track; incomplete files will not be published in case of failure or cancellation.</summary>
    public Task<AudioExportResult> ExportAsync(AudioExportRequest request, IProgress<AudioExportProgress>? progress = null,
        CancellationToken cancellationToken = default) => ExportAsync(request, progress, null, cancellationToken);

    /// <summary>Export the complete source track and commit it before releasing the file.</summary>
    public async Task<AudioExportResult> ExportAsync(AudioExportRequest request, IProgress<AudioExportProgress>? progress,
        Action? beforeCommit, CancellationToken cancellationToken)
    {
        AudioExportRequestValidator.Validate(request);
        cancellationToken.ThrowIfCancellationRequested();
        await using var transaction = new ExportOutputTransaction(request.OutputPath);
        try
        {
            var ffmpeg = ExportExecutable.Resolve("ffmpeg", request.FfmpegPath);
            var job = new ExportWorkerJob(JsonSerializer.SerializeToElement(request.Project, ExportWire.Options),
                Path.GetFullPath(request.ProjectDirectory), transaction.TemporaryDirectory, transaction.Extension,
                ffmpeg, ExportWorkerOperation.AUDIO, ProtocolVersion: ExportWire.VERSION)
            {
                Audio = new(request.Format, request.Bitrate)
            };
            var completed = await ExportWorkerClient.RunAsync(JsonSerializer.Serialize(job, ExportWire.Options),
                request.WorkerPath, transaction.TemporaryDirectory, message =>
                {
                    progress?.Report(new(new(message.PositionNumerator, message.PositionDenominator), message.Fraction,
                        message.Stage ?? "encoding"));
                }, cancellationToken).ConfigureAwait(false);
            var receipt = ValidateCompleted(request, completed);
            transaction.Commit(beforeCommit, cancellationToken);
            progress?.Report(new(MediaTime.Zero, 1, "complete"));
            return new(transaction.OutputPath, receipt.SourceStreamIndex, receipt.Codec, receipt.SampleRate, receipt.Channels);
        }
        catch (Exception error)
        {
            transaction.RecordFailure(error);
            throw;
        }
    }

    internal static AudioExportReceipt ValidateCompleted(AudioExportRequest request, ExportWorkerMessage completed)
    {
        var receipt = completed.Audio;
        if (completed.Operation != ExportWorkerOperation.AUDIO || receipt is null || !receipt.OutputVerified ||
            receipt.SourceStreamIndex < 0 || string.IsNullOrWhiteSpace(receipt.Codec) || receipt.SampleRate <= 0 || receipt.Channels <= 0 ||
            request.Project.Media?.AudioStreamIndex is { } selected && receipt.SourceStreamIndex != selected ||
            request.Format != AudioFileFormat.Copy && receipt.Codec != AudioExportCapabilities.GetCodec(request.Format) ||
            completed.Frames != 0 || completed.Encoder is not null || completed.Decoder is not null ||
            completed.OutputColor is not null || completed.RateControl is not null || completed.OutputGeometry is not null ||
            completed.SubtitleMux is not null)
        {
            throw new InvalidDataException("The export worker did not confirm the audio track and final audio verification. Output was not committed.");
        }

        return receipt;
    }
}
