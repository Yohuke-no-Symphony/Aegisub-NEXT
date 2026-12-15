using AegiNext.Media.Processes;
using System.Globalization;
using System.Security.Cryptography;
using AegiNext.Core.Media;
using AegiNext.Core.Timing;

namespace AegiNext.Media.Probing;

/// <summary>
/// By using the fixed version of the restricted ffprobe process, complete actual PTS and keyframe indices are established.
/// </summary>
public sealed class FfprobeVideoTimingProbe
{
    private readonly FfprobeOptions options;

    /// <summary>
    /// Specify the full path of the tool, scanning timeout, and output budget. The tool will not be installed, and PATH rollback will not be performed.
    /// </summary>
    public FfprobeVideoTimingProbe(FfprobeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;
    }

    /// <summary>
    /// All frames of the target video stream are displayed during scanning. Canceling the process, encountering a timeout, or exceeding the allowed output size will cause the sub-process to terminate and be reclaimed by the system.
    /// </summary>
    public async Task<VideoTimingIndex> ProbeAsync(string filePath, int streamIndex, MediaTime origin,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = Path.GetFullPath(filePath);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The media file does not exist.", sourcePath);
        }

        var sourceInfo = new FileInfo(sourcePath);
        var sourceLength = sourceInfo.Length;
        var sourceModifiedAt = sourceInfo.LastWriteTimeUtc;
        var sourceCreatedAt = sourceInfo.CreationTimeUtc;

        var hash = await HashToolAsync(cancellationToken).ConfigureAwait(false);
        var identityOutput = await RunAsync(
            ["-v", "error", "-of", "json", "-show_program_version", "-show_library_versions"], cancellationToken).ConfigureAwait(false);
        var identity = FfprobeToolchain.ReadIdentity(identityOutput.StandardOutput, options.ExecutablePath, hash);
        var framesOutput = await RunAsync(
            ["-v", "error", "-of", "json", "-show_program_version", "-show_library_versions", "-show_streams", "-show_frames",
                "-select_streams", streamIndex.ToString(CultureInfo.InvariantCulture),
                "-show_entries", "stream=index,codec_type,time_base:frame=stream_index,key_frame,pts,best_effort_timestamp",
                "-protocol_whitelist", "file", "-probesize", "10485760", "-analyzeduration", "10000000", "-i", sourcePath],
            cancellationToken).ConfigureAwait(false);
        if (await HashToolAsync(cancellationToken).ConfigureAwait(false) != hash)
        {
            throw new InvalidDataException("The media tool changed during scanning; run the operation again.");
        }

        var index = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observed = FfprobeToolchain.ReadIdentity(framesOutput.StandardOutput, options.ExecutablePath, hash);
            if (observed.Version != identity.Version || observed.LibraryVersions.Count != identity.LibraryVersions.Count ||
                observed.LibraryVersions.Any(pair => !identity.LibraryVersions.TryGetValue(pair.Key, out var expected) || pair.Value != expected))
            {
                throw new InvalidDataException("The media tool changed during scanning; run the operation again.");
            }

            return FfprobeVideoTimingJsonReader.Read(framesOutput.StandardOutput, streamIndex, origin, cancellationToken);
        }, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        sourceInfo.Refresh();
        if (!sourceInfo.Exists || sourceInfo.Length != sourceLength || sourceInfo.LastWriteTimeUtc != sourceModifiedAt ||
            sourceInfo.CreationTimeUtc != sourceCreatedAt)
        {
            throw new InvalidDataException("The media file changed during scanning; run the operation again.");
        }

        return index;
    }

    private async Task<MediaToolProcessOutput> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        var result = await MediaToolProcess.RunAsync(options.ExecutablePath, arguments, options.Timeout,
            options.MaximumOutputCharacters, options.MaximumErrorCharacters, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || !string.IsNullOrWhiteSpace(result.StandardError))
        {
            throw new InvalidDataException($"ffprobe video frame scanning exited with code {result.ExitCode}: {result.StandardError}");
        }

        return result;
    }

    private async Task<string> HashToolAsync(CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(options.ExecutablePath);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }
}
