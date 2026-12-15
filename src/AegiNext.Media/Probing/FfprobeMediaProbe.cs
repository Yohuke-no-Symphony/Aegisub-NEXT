using AegiNext.Media.Processes;
using System.Security.Cryptography;

namespace AegiNext.Media.Probing;

/// <summary>
/// Using restricted independent processes to detect local media assets, ensuring that all stream-level details and tool sources are properly preserved.
/// </summary>
public sealed class FfprobeMediaProbe
{
    private readonly FfprobeOptions options;

    /// <summary>
    /// Creating detectors; no attempts will be made to search for, install, or replace any tools.
    /// </summary>
    public FfprobeMediaProbe(FfprobeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;
    }

    /// <summary>
    /// After verifying the tool version, the system reads the information stored in the local file stream. Any attempts to cancel the process, handle timeouts, or exceed the allowed output limits will result in the process being stopped, and the sub-process will be waited to exit.
    /// </summary>
    public async Task<MediaProbeReport> ProbeAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = Path.GetFullPath(filePath);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The media file does not exist.", sourcePath);
        }

        var hash = await HashToolAsync(cancellationToken).ConfigureAwait(false);
        var identityOutput = await RunAsync(["-v", "error", "-of", "json", "-show_program_version", "-show_library_versions"], cancellationToken).ConfigureAwait(false);
        var identity = FfprobeToolchain.ReadIdentity(identityOutput.StandardOutput, options.ExecutablePath, hash);
        string[] additionalSections = options.IncludeSourceMetadata ? ["-show_chapters", "-show_programs", "-show_stream_groups"] : [];
        var mediaOutput = await RunAsync(
            ["-v", "error", "-of", "json", "-show_program_version", "-show_library_versions", "-show_streams", "-show_format",
                .. additionalSections, "-protocol_whitelist", "file", "-probesize", "10485760", "-analyzeduration", "10000000", "-i", sourcePath], cancellationToken).ConfigureAwait(false);
        var observed = FfprobeToolchain.ReadIdentity(mediaOutput.StandardOutput, options.ExecutablePath, hash);
        if (observed.Version != identity.Version ||
            observed.LibraryVersions.Count != identity.LibraryVersions.Count ||
            observed.LibraryVersions.Any(pair => !identity.LibraryVersions.TryGetValue(pair.Key, out var expected) || pair.Value != expected) ||
            await HashToolAsync(cancellationToken).ConfigureAwait(false) != hash)
        {
            throw new InvalidDataException("The media tool changed during probing; run the operation again.");
        }

        var (asset, sourceMetadata) = FfprobeJsonReader.Read(mediaOutput.StandardOutput, options.IncludeSourceMetadata);
        return new(sourcePath, asset, identity,
            string.Join(Environment.NewLine, new[] { identityOutput.StandardError, mediaOutput.StandardError }.Where(value => value.Length > 0)))
        {
            SourceMetadata = sourceMetadata
        };
    }

    private async Task<MediaToolProcessOutput> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        var result = await MediaToolProcess.RunAsync(options.ExecutablePath, arguments, options.Timeout,
            options.MaximumOutputCharacters, options.MaximumErrorCharacters, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidDataException($"ffprobe exited with code {result.ExitCode}: {result.StandardError}");
        }

        return result;
    }

    private async Task<string> HashToolAsync(CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(options.ExecutablePath);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }
}
