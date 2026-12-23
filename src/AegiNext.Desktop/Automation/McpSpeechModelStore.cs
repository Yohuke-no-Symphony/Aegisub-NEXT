using System.Text;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed class McpSpeechModelStore(string preferencesDirectory, HttpClient? httpClient = null)
    : WhisperModelStore(preferencesDirectory, httpClient, McpWhisperRuntime.ProbeModelAsync)
{
    private string ComputeModePath => Path.Combine(DirectoryPath, "compute-mode");

    internal McpSpeechComputeMode ReadComputeMode()
    {
        try
        {
            using var stream = OpenForRead(ComputeModePath);
            if (stream.Length is not (3 or 4 or 6))
            {
                return McpSpeechComputeMode.AUTO;
            }

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd() switch
            {
                "cpu" => McpSpeechComputeMode.CPU,
                "gpu" => McpSpeechComputeMode.GPU,
                "coreml" => McpSpeechComputeMode.COREML,
                "npu" => McpSpeechComputeMode.NPU,
                _ => McpSpeechComputeMode.AUTO
            };
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return McpSpeechComputeMode.AUTO;
        }
    }

    internal Task SaveComputeModeAsync(McpSpeechComputeMode mode, CancellationToken cancellationToken)
    {
        var value = mode switch
        {
            McpSpeechComputeMode.AUTO => "auto",
            McpSpeechComputeMode.CPU => "cpu",
            McpSpeechComputeMode.GPU => "gpu",
            McpSpeechComputeMode.COREML => "coreml",
            McpSpeechComputeMode.NPU => "npu",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        return McpSettingsFile.WritePrivateFileAsync(ComputeModePath, Encoding.UTF8.GetBytes(value), cancellationToken);
    }
}
