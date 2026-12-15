using System.Text.Json;
using AegiNext.Media.Processes;

namespace AegiNext.Media.Probing;

/// <summary>Unified parsing of fixed media tools distributed with the application; developed to operate in a way that allows explicit configuration and PATH.</summary>
public static class MediaToolchain
{
    /// <summary>Obtained the complete ffprobe path for media detection.</summary>
    public static string ResolveFfprobe(string? explicitPath = null) => Resolve("ffprobe", explicitPath);

    /// <summary>Obtained the complete ffmpeg path required for encoding and multiplexing audio tracks.</summary>
    public static string ResolveFfmpeg(string? explicitPath = null) => Resolve("ffmpeg", explicitPath);

    /// <summary>Verified that the FFmpeg executable meets the requirements of the toolchain version contract specified in the application.</summary>
    public static async Task ValidateFfmpegAsync(string executablePath, CancellationToken cancellationToken = default)
    {
        var identity = await MediaToolProcess.RunAsync(executablePath, ["-version"], TimeSpan.FromSeconds(10),
            65536, 65536, cancellationToken).ConfigureAwait(false);
        using var resource = typeof(MediaToolchain).Assembly.GetManifestResourceStream("AegiNext.Media.Probing.ffmpeg-toolchain.json")
            ?? throw new InvalidOperationException("The embedded FFmpeg tool version contract is missing.");
        using var manifest = JsonDocument.Parse(resource);
        var first = identity.StandardOutput.Split('\n', 2)[0];
        if (identity.ExitCode != 0 || !manifest.RootElement.GetProperty("acceptedVersionStrings").EnumerateArray()
                .Any(version => first.StartsWith($"ffmpeg version {version.GetString()} ", StringComparison.Ordinal)))
        {
            throw new NotSupportedException("The FFmpeg version required for audio-track reuse does not match.");
        }
    }

    private static string Resolve(string name, string? explicitPath) => Resolve(name, explicitPath,
        AppContext.BaseDirectory, Environment.GetEnvironmentVariable($"AEGINEXT_{name.ToUpperInvariant()}_PATH"),
        Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsWindows());

    internal static string Resolve(string name, string? explicitPath, string directory, string? configuredPath,
        string? searchPath, bool windows)
    {
        var executable = name + (windows ? ".exe" : string.Empty);
        var bundled = File.Exists(Path.Combine(directory, "media-runtime.json"));
        if (bundled)
        {
            return Require(Path.Combine(directory, "tools", executable), name);
        }

        var configured = explicitPath ?? configuredPath;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Require(configured, name);
        }

        foreach (var candidateDirectory in new[] { Path.Combine(directory, "tools"), directory }
                     .Concat((searchPath ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)))
        {
            var candidate = candidateDirectory.Trim().Trim('"');
            if (Path.IsPathFullyQualified(candidate) && File.Exists(Path.Combine(candidate, executable)))
            {
                return Path.GetFullPath(Path.Combine(candidate, executable));
            }
        }

        throw new FileNotFoundException($"{name} was not found; the release package requires tools/{executable}. Development runs can set AEGINEXT_{name.ToUpperInvariant()}_PATH.", executable);
    }

    private static string Require(string path, string name)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new FileNotFoundException($"An absolute path to an existing {name} executable is required; check that the application's media runtime is complete.", path);
        }

        return Path.GetFullPath(path);
    }
}
