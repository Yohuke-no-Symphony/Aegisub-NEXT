using System.IO.Pipes;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class McpSubtitleJobUiTests
{
    [AvaloniaFact]
    public async Task ReplacingSubtitlesOverTheDesktopPipeCommitsOnceAndSavesTheReviewedRevision()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var token = timeout.Token;
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await using var coordinator = new DesktopStartupCoordinator(_ => { }, () => { }, application, dialogs: new StartupTestDialogService());
        coordinator.Start();
        await coordinator.StartupCompletion.WaitAsync(token);
        var opened = await coordinator.CreateProjectInWelcomeAsync(new("MCP subtitles", environment.DirectoryPath), token);
        Assert.Equal(ProjectOpenStatus.OPENED, opened.Status);
        var session = Assert.IsType<WorkbenchSession>(coordinator.ProjectSession);
        await session.WaitForProjectIdleAsync();

        var profile = new McpProfile(environment.DirectoryPath);
        await using var server = new NamedPipeServerStream(profile.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var registered = new TaskCompletionSource<McpDesktopHello>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var automation = new McpDesktopAutomation(coordinator, profile);
        await server.WaitForConnectionAsync(token);
        await using var pipe = new McpPipeConnection(server, (_, method, payload, _) =>
        {
            if (method == "hello")
            {
                registered.TrySetResult(payload.Deserialize<McpDesktopHello>(McpJson.Options)!);
            }
            return Task.FromResult<object?>(true);
        });
        var hello = await registered.Task.WaitAsync(token);
        var project = Assert.IsType<McpProjectDescription>(hello.Registration.Project);
        var projectId = project.ProjectId;
        var trackId = session.CurrentTrackId;
        var expectedRevision = project.Revision;
        var requestId = Guid.NewGuid();
        var subtitles = Enumerable.Range(0, 17).Select(i => new
        {
            start = new MediaTime(i), end = new MediaTime(i + 1), text = $"Line {i}",
            colorTagName = i == 7 ? "Review" : null, colorHex = i == 7 ? "#AA0000" : null
        }).ToArray();
        var args = new { projectId, trackId, expectedRevision, requestId, scope = "track", subtitles };
        var job = await CallAsync("replace_subtitles", args);
        var result = await CompleteAsync(job);
        Assert.Equal(expectedRevision + 1, result.GetProperty("revision").GetInt64());
        Assert.Equal(17, result.GetProperty("subtitleIds").GetArrayLength());
        var retry = await CallAsync("replace_subtitles", args);
        Assert.Equal(job.GetProperty("jobId").GetGuid(), retry.GetProperty("jobId").GetGuid());
        var conflict = await Assert.ThrowsAsync<McpOperationException>(() =>
            CallAsync("replace_subtitles", args with { requestId = Guid.NewGuid() }));
        Assert.Equal("revision_conflict", conflict.Code);
        var mismatch = await Assert.ThrowsAsync<McpOperationException>(() =>
            CallAsync("replace_subtitles", args with { subtitles = subtitles[..1] }));
        Assert.Equal("request_id_conflict", mismatch.Code);
        Assert.Equal(expectedRevision + 1, session.TaskInputRevision);

        var saved = await CompleteAsync(await CallAsync("project_save",
            new { projectId, expectedRevision = session.TaskInputRevision, requestId = Guid.NewGuid() }));
        var document = await ProjectStore.LoadAsync(saved.GetProperty("path").GetString()!, token);
        Assert.Equal(17, document.Subtitles.Length);
        Assert.Equal(Assert.Single(document.ColorTags).Id, document.Subtitles[7].ColorTagId);
        Assert.Equal(result.GetProperty("subtitleIds").EnumerateArray().Select(id => id.GetGuid()), document.Subtitles.Select(line => line.Id));

        async Task<JsonElement> CallAsync(string name, object arguments)
        {
            var call = new McpToolCall("test", name, JsonSerializer.SerializeToElement(arguments, McpJson.Options));
            return (await pipe.CallAsync<McpToolResult>("call_tool", call, token)).Data;
        }

        async Task<JsonElement> CompleteAsync(JsonElement ticket)
        {
            var poll = new { jobId = ticket.GetProperty("jobId").GetGuid(), instanceId = hello.Registration.InstanceId };
            while (true)
            {
                var response = await CallAsync("get_job", poll);
                if (response.GetProperty("status").GetString() is not ("queued" or "running"))
                {
                    Assert.True(response.GetProperty("status").GetString() == "completed", response.GetRawText());
                    return response.GetProperty("result");
                }
                await Task.Delay(10, token);
            }
        }
    }
}
