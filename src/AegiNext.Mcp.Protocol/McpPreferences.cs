using System.Text;
using System.Text.Json.Serialization;

namespace AegiNext.Mcp.Protocol;

public sealed record McpPreferences(int Port = McpPreferences.DEFAULT_PORT, string TimingRequirements = "")
{
    public const int DEFAULT_PORT = 17865;
    public const int MAXIMUM_FILE_BYTES = 64 * 1024;
    public const int MAXIMUM_TIMING_REQUIREMENTS_BYTES = 8192;

    public bool Enabled { get; init; } = true;

    [JsonIgnore]
    public string Endpoint => $"http://127.0.0.1:{Port}/mcp";

    public void Validate()
    {
        if (Port is < 1 or > 65535)
        {
            throw new McpOperationException("invalid_port", "The port must be between 1 and 65535.");
        }
        if (TimingRequirements is null || Encoding.UTF8.GetByteCount(TimingRequirements) > MAXIMUM_TIMING_REQUIREMENTS_BYTES)
        {
            throw new McpOperationException("invalid_timing_requirements", "Timing requirements must fit in 8192 UTF-8 bytes.");
        }
    }
}
