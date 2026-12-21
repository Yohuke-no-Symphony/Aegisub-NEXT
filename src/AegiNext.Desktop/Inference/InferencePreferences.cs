using System.Text;
using AegiNext.Desktop.Automation;
using AegiNext.Inference;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Inference;

internal static class InferencePreferences
{
    internal static string? CoreMLCacheDirectory => InferenceHardware.IsAppleSilicon &&
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 0 } profile
        ? Path.Combine(profile, "Library", "Caches", "AegiNext", "Koumori")
        : null;

    internal static InferenceBackend? Read(string preferencesDirectory, InferenceEngine engine)
    {
        if (engine == InferenceEngine.Whisper)
        {
            return new McpSpeechModelStore(preferencesDirectory).ReadComputeMode() switch
            {
                McpSpeechComputeMode.CPU => InferenceBackend.Cpu,
                McpSpeechComputeMode.GPU => InferenceBackend.Gpu,
                McpSpeechComputeMode.NPU => InferenceBackend.Npu,
                McpSpeechComputeMode.COREML => InferenceBackend.CoreML,
                _ => null
            };
        }

        try
        {
            using var stream = File.Open(GetPath(preferencesDirectory, engine), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd() switch
            {
                "cpu" => InferenceBackend.Cpu,
                "gpu" => InferenceBackend.Gpu,
                "npu" => InferenceBackend.Npu,
                "coreml" => InferenceBackend.CoreML,
                _ => null
            };
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static Task SaveAsync(string directory, InferenceEngine engine, InferenceBackend? backend, CancellationToken token)
    {
        if (engine == InferenceEngine.Whisper)
        {
            var mode = backend switch
            {
                null => McpSpeechComputeMode.AUTO,
                InferenceBackend.Cpu => McpSpeechComputeMode.CPU,
                InferenceBackend.Gpu => McpSpeechComputeMode.GPU,
                InferenceBackend.Npu => McpSpeechComputeMode.NPU,
                InferenceBackend.CoreML => McpSpeechComputeMode.COREML,
                _ => throw new ArgumentOutOfRangeException(nameof(backend))
            };
            return new McpSpeechModelStore(directory).SaveComputeModeAsync(mode, token);
        }

        var text = backend?.ToString().ToLowerInvariant() ?? "auto";
        return McpSettingsFile.WritePrivateFileAsync(GetPath(directory, engine), Encoding.UTF8.GetBytes(text), token);
    }

    private static string GetPath(string directory, InferenceEngine engine) =>
        Path.Combine(directory, "models", engine.ToString().ToLowerInvariant(), "compute-mode");
}
