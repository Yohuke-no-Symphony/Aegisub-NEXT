using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Automation;

internal static class McpWhisperRuntime
{
    internal const string METAL = "metal";
    internal const string VULKAN = "vulkan";
    private const string VERSION = "1.9.6";
    private const uint MODEL_MAGIC = 0x67676d6c;
    private const int MODEL_HEADER_BYTES = sizeof(int) * 12;
    private const int SAMPLE_RATE = 16_000;
    private const int SILENCE_BYTES = SAMPLE_RATE * sizeof(short);
    private const int PROBE_JSON_MAXIMUM_BYTES = 64 * 1024;

    internal static string? FindExecutable() => FindExecutable(OperatingSystem.IsWindows() ? "whisper-cli.exe" : "whisper-cli",
        "AEGINEXT_WHISPER_PATH");

    internal static McpWhisperTranscriber CreateTranscriber() => new(FindExecutable(), FindAccelerator(), RunAsync);

    internal static (string Path, string Backend)? FindAccelerator()
    {
        if (OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
        {
            var metal = FindExecutable("whisper-cli-metal", "AEGINEXT_WHISPER_GPU_PATH");
            return metal is null ? null : (metal, METAL);
        }
        if (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            var vulkan = FindExecutable("whisper-cli-vulkan.exe", "AEGINEXT_WHISPER_GPU_PATH");
            return vulkan is null ? null : (vulkan, VULKAN);
        }
        return null;
    }

    private static string? FindExecutable(string name, string configurationVariable)
    {
        var directory = AppContext.BaseDirectory;
        var bundled = Path.Combine(directory, "tools", name);
        if (File.Exists(bundled))
        {
            return bundled;
        }

        var configured = Environment.GetEnvironmentVariable(configurationVariable);
        return !File.Exists(Path.Combine(directory, "media-runtime.json")) && configured is not null &&
            Path.IsPathFullyQualified(configured) && File.Exists(configured) ? configured : null;
    }

    private static Task<MediaToolProcessOutput> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout,
        string directory, CancellationToken cancellationToken, MediaToolProcessMonitor? monitor)
    {
        var queryingVersion = arguments.Count == 1 && arguments[0] == "--version";
        return MediaToolProcess.RunAsync(executable, arguments, timeout, queryingVersion ? 4096 : 65536, queryingVersion ? 4096 : 65536,
            cancellationToken, directory, captureStandardOutput: queryingVersion, monitor: monitor);
    }

    internal static bool IsCompatible(MediaToolProcessOutput output) =>
        output.ExitCode == 0 && output.StandardOutput.Trim() == "whisper.cpp version: " + VERSION;

    internal static async Task<string> RequireCompatibleAsync(CancellationToken cancellationToken)
    {
        var executable = FindExecutable() ?? throw new McpOperationException("speech_runtime_unavailable",
            "The AegiNext Whisper executable is unavailable in this build.");
        var version = await MediaToolProcess.RunAsync(executable, ["--version"], TimeSpan.FromSeconds(10), 4096, 4096,
            cancellationToken).ConfigureAwait(false);
        if (!IsCompatible(version))
        {
            throw new McpOperationException("speech_runtime_unavailable", "The AegiNext Whisper executable is incompatible.");
        }

        return executable;
    }

    internal static async Task ValidateHeaderAsync(FileStream input, CancellationToken cancellationToken)
    {
        var magic = new byte[sizeof(uint)];
        if (input.Length <= MODEL_HEADER_BYTES || await input.ReadAsync(magic, cancellationToken).ConfigureAwait(false) != magic.Length ||
            BinaryPrimitives.ReadUInt32LittleEndian(magic) != MODEL_MAGIC)
        {
            throw new InvalidDataException("Select a compatible whisper.cpp GGML model (.bin).");
        }

        input.Position = 0;
    }

    internal static async Task<bool> ProbeModelAsync(string stagedModelPath, CancellationToken cancellationToken)
    {
        var executable = await RequireCompatibleAsync(cancellationToken).ConfigureAwait(false);
        var directory = Path.GetDirectoryName(stagedModelPath)!;
        const string AUDIO_FILE = "model-probe.wav";
        const string RESULT_BASE = "model-probe";
        await File.WriteAllBytesAsync(Path.Combine(directory, AUDIO_FILE), CreateProbeAudio(), cancellationToken).ConfigureAwait(false);
        var result = await MediaToolProcess.RunAsync(executable,
            ["--model", Path.GetFileName(stagedModelPath), "--file", AUDIO_FILE, "--language", "en", "--no-gpu", "--no-prints",
                "--beam-size", "1", "--best-of", "1", "--no-fallback", "--output-json", "--output-file", RESULT_BASE],
            TimeSpan.FromMinutes(2), 65536, 65536, cancellationToken, directory, captureStandardOutput: false).ConfigureAwait(false);
        var path = new FileInfo(Path.Combine(directory, RESULT_BASE + ".json"));
        if (result.ExitCode != 0 || !path.Exists || path.Length is 0 or > PROBE_JSON_MAXIMUM_BYTES)
        {
            throw new InvalidDataException("The bundled whisper.cpp runtime could not load this model.");
        }

        try
        {
            await using var stream = path.OpenRead();
            using var response = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (response.RootElement.ValueKind == JsonValueKind.Object && response.RootElement.TryGetProperty("model", out var model) &&
                model.ValueKind == JsonValueKind.Object && model.TryGetProperty("multilingual", out var multilingual) &&
                multilingual.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return !multilingual.GetBoolean();
            }
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Whisper returned an invalid model verification result.", exception);
        }

        throw new InvalidDataException("Whisper returned an invalid model verification result.");
    }

    private static byte[] CreateProbeAudio()
    {
        var wave = new byte[44 + SILENCE_BYTES];
        using var writer = new BinaryWriter(new MemoryStream(wave, writable: true));
        writer.Write("RIFF"u8);
        writer.Write(36 + SILENCE_BYTES);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SAMPLE_RATE);
        writer.Write(SAMPLE_RATE * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(SILENCE_BYTES);
        return wave;
    }
}
