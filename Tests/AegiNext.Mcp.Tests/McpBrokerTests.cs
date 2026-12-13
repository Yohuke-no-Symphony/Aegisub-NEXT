using System.IO.Pipes;
using System.Text.Json;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Mcp.Tests;

public sealed class McpBrokerTests
{
    [Fact]
    public async Task OnlyTheRequirementsToolReturnsTimingInstructions()
    {
        const string REQUIREMENTS = "# 字幕\n按停顿断句。";
        var directory = Directory.CreateTempSubdirectory();
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = lifetime.Token;
        var profile = new McpProfile(directory.FullName);
        var broker = new McpBroker(profile);
        var instanceId = Guid.NewGuid();
        var running = Task.CompletedTask;
        try
        {
            await McpSettingsFile.WriteAsync(profile, new(TimingRequirements: REQUIREMENTS) { Enabled = false }, token);
            running = broker.RunAsync(token);
            await using var stream = new NamedPipeClientStream(".", profile.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await stream.ConnectAsync(token);
            await using var desktop = new McpPipeConnection(stream, ReplyAsync);
            var hello = new McpDesktopHello(new(McpProfile.PIPE_VERSION, instanceId, Environment.ProcessId, null), []);
            Assert.True(await desktop.CallAsync<bool>("hello", hello, token));
            var requirements = await broker.CallToolAsync(new("test", "get_timing_requirements", McpJson.Schema("{}")), token);
            Assert.Equal(REQUIREMENTS, requirements.Data.GetProperty("timingRequirements").GetString());

            foreach (var name in new[] { "extract_media", "transcribe_clip", "run_timing_analysis", "get_timing_result", "apply_timing_result",
                         "run_speaker_analysis", "get_speaker_result", "get_speaker_audio", "get_speaker_evidence", "apply_speaker_result" })
            {
                var args = JsonSerializer.SerializeToElement(new { instanceId, jobId = Guid.NewGuid(), toolName = name });
                var forwarded = await broker.CallToolAsync(new("test", name, args), token);
                Assert.Equal(args.GetRawText(), forwarded.Data.GetRawText());
                Assert.Equal(new byte[] { 1, 2 }, forwarded.Audio!.Data);
                Assert.Equal(new byte[] { 3, 4 }, Assert.Single(forwarded.Images!).Data);
                foreach (var status in new[] { "queued", "running", "completed", "failed", "cancelled" })
                {
                    var poll = JsonSerializer.SerializeToElement(new { instanceId, toolName = name, status,
                        result = status == "completed" ? new { revision = 3 } : null,
                        error = status == "failed" ? new { code = "example" } : null });
                    var job = await broker.CallToolAsync(new("test", "get_job", poll), token);
                    Assert.Equal(poll.GetRawText(), job.Data.GetRawText());
                    if (status == "completed")
                    {
                        Assert.Equal("audio/wav", job.Audio?.MimeType);
                        Assert.Equal(new byte[] { 1, 2 }, job.Audio!.Data);
                    }
                }
            }
        }
        finally
        {
            await lifetime.CancelAsync();
            try
            {
                await running;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            finally
            {
                directory.Delete(recursive: true);
            }
        }
    }

    private static Task<object?> ReplyAsync(McpPipeConnection connection, string method, JsonElement message, CancellationToken token)
    {
        Assert.Equal("call_tool", method);
        var call = message.Deserialize<McpToolCall>(McpJson.Options)!;
        return Task.FromResult<object?>(new McpToolResult(call.Arguments, [new("image/png", [3, 4])], new("audio/wav", [1, 2])));
    }
}
