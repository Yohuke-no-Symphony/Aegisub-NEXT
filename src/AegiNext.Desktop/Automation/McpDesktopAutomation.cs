using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;
using Avalonia.Threading;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpDesktopAutomation : IAsyncDisposable
{
    private readonly DesktopStartupCoordinator startup;
    private readonly McpProfile profile;
    private readonly McpProjectLifecycleTools lifecycle;
    private readonly McpMediaTools media = new();
    private readonly McpProjectTools projects = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim writes = new(1, 1);
    private readonly Dictionary<Guid, McpDesktopJob> jobs = [];
    private readonly Dictionary<(string Client, Guid Request), McpMutationReceipt> receipts = [];
    private readonly Guid instanceId = Guid.NewGuid();
    private readonly Task connectionLoop;
    private McpPipeConnection? connection;
    private WorkbenchSession? subscribedSession;
    private Guid? subscribedProject;
    private CancellationTokenSource projectLifetime = new();

    internal McpDesktopAutomation(DesktopStartupCoordinator startup, McpProfile profile)
    {
        this.startup = startup;
        this.profile = profile;
        lifecycle = new(startup);
        startup.ProjectSessionChanged += OnProjectChanged;
        SubscribeProject();
        connectionLoop = Task.Run(ConnectAsync);
    }

    private static readonly McpToolDefinition[] toolDefinitions =
    [
        .. McpProjectLifecycleTools.Definitions,
        .. McpMediaTools.Definitions,
        .. McpProjectTools.Definitions,
        new("get_job", "Read the status and verified result of an AegiNext job. Supply the instanceId returned when starting it.",
            McpJson.Schema("""{"type":"object","properties":{"jobId":{"type":"string"}},"required":["jobId"]}"""),
            true, SessionOptional: true),
        new("cancel_job", "Request cancellation of an AegiNext job that has not finished.",
            McpJson.Schema("""{"type":"object","properties":{"jobId":{"type":"string"}},"required":["jobId"]}"""),
            false, SessionOptional: true)
    ];

    private async Task ConnectAsync()
    {
        var token = lifetime.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var client = await TryConnectAsync(120, token).ConfigureAwait(false);
                if (client is null)
                {
                    StartBroker();
                    client = await TryConnectAsync(2500, token).ConfigureAwait(false);
                }
                if (client is not null)
                {
                    await using var pipe = new McpPipeConnection(client, OnRequestAsync);
                    using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
                    handshake.CancelAfter(TimeSpan.FromSeconds(5));
                    var registration = await Dispatcher.UIThread.InvokeAsync(GetRegistration, DispatcherPriority.Background, handshake.Token);
                    await pipe.CallAsync<bool>("hello", new McpDesktopHello(registration, toolDefinitions), handshake.Token).ConfigureAwait(false);
                    Volatile.Write(ref connection, pipe);
                    try
                    {
                        await pipe.Completion.WaitAsync(token).ConfigureAwait(false);
                    }
                    finally
                    {
                        Volatile.Write(ref connection, null);
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or McpOperationException or
                                          InvalidOperationException or System.ComponentModel.Win32Exception or OperationCanceledException)
            {
                Trace.TraceWarning("AegiNext MCP: {0}", error.Message);
            }
            await Task.Delay(500, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<NamedPipeClientStream?> TryConnectAsync(int timeoutMilliseconds, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", profile.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeoutMilliseconds, token).ConfigureAwait(false);
            return pipe;
        }
        catch (TimeoutException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private void StartBroker()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "aegn-mcp.exe" : "aegn-mcp");
        if (!File.Exists(executable))
        {
            return;
        }
        profile.EnsurePrivateDirectory();
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("--preferences-directory");
        start.ArgumentList.Add(profile.PreferencesDirectory);
        using var process = Process.Start(start);
    }

    internal Task<McpServiceStatus> GetStatusAsync(CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("get_status", cancellationToken: token);

    internal Task<McpServiceStatus> SaveSettingsAsync(McpPreferencesChange preferences, CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("save_settings", preferences, token);

    internal Task<McpServiceStatus> RegisterClientAsync(McpClientCredential credential, CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("register_client", credential, token);

    internal Task<McpServiceStatus> RevokeClientAsync(string clientId, CancellationToken token) =>
        GetConnection().CallAsync<McpServiceStatus>("revoke_client", clientId, token);

    private McpPipeConnection GetConnection() => Volatile.Read(ref connection) ??
        throw new McpOperationException("service_unavailable", "The local MCP service is unavailable.");

    internal async Task<bool> ActivateOtherInstanceAsync(string path, CancellationToken token)
    {
        if (Volatile.Read(ref connection) is not { } pipe)
        {
            return false;
        }
        try
        {
            var processId = await pipe.CallAsync<int>("find_project_owner", new McpActivation(path), token);
            if (processId == 0)
            {
                return false;
            }
            DesktopStartupCoordinator.AllowMcpForegroundActivation(processId);
            return await pipe.CallAsync<bool>("activate_project", new McpActivation(path, processId), token);
        }
        catch (Exception error) when (error is IOException or McpOperationException)
        {
            Trace.TraceWarning("AegiNext MCP window activation: {0}", error.Message);
            return false;
        }
    }

    private async Task<object?> OnRequestAsync(McpPipeConnection pipe, string method, JsonElement data, CancellationToken token)
    {
        switch (method)
        {
            case "get_registration":
                return await Dispatcher.UIThread.InvokeAsync(GetRegistration, DispatcherPriority.Background, token);
            case "owns_project":
            case "activate_project":
                var activation = data.Deserialize<McpActivation>(McpJson.Options) ??
                    throw new McpOperationException("invalid_arguments", "No project path was supplied.");
                return await Dispatcher.UIThread.InvokeAsync(() => method == "owns_project"
                    ? startup.OwnsProject(activation.Path) : startup.TryActivateProject(activation.Path), DispatcherPriority.Normal, token);
            case "call_tool":
                var call = data.Deserialize<McpToolCall>(McpJson.Options) ??
                    throw new McpOperationException("invalid_arguments", "The local MCP tool call was invalid.");
                var dispatched = await Dispatcher.UIThread.InvokeAsync<Task<McpToolResult>>(() => InvokeAsync(call, token),
                    DispatcherPriority.Normal, token);
                return await dispatched.ConfigureAwait(false);
            default:
                throw new McpOperationException("unknown_method", "Unknown local MCP method.");
        }
    }

    private McpRegistration GetRegistration()
    {
        var session = startup.ProjectSession;
        return new(McpProfile.PIPE_VERSION, instanceId, Environment.ProcessId, session?.McpProjectId is { } projectId
            ? new(projectId, session.ProjectDisplayName, session.ProjectPath, session.TaskInputRevision, session.Editor.HasUnsavedChanges)
            : null);
    }

    private void SubscribeProject()
    {
        var session = startup.ProjectSession;
        if (!ReferenceEquals(subscribedSession, session))
        {
            if (subscribedSession is not null)
            {
                subscribedSession.McpProjectChanged -= OnProjectChanged;
            }
            subscribedSession = session;
            if (session is not null)
            {
                session.McpProjectChanged += OnProjectChanged;
            }
        }
        if (subscribedProject != session?.McpProjectId)
        {
            var oldLifetime = projectLifetime;
            projectLifetime = new();
            subscribedProject = session?.McpProjectId;
            oldLifetime.Cancel();
            oldLifetime.Dispose();
        }
    }

    private void OnProjectChanged(object? sender, EventArgs e)
    {
        SubscribeProject();
        if (Volatile.Read(ref connection) is { } pipe)
        {
            _ = PublishRegistrationAsync(pipe, GetRegistration());
        }
    }

    private async Task PublishRegistrationAsync(McpPipeConnection pipe, McpRegistration registration)
    {
        try
        {
            await pipe.CallAsync<bool>("update_registration", registration, lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or McpOperationException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private Task<McpToolResult> InvokeAsync(McpToolCall call, CancellationToken token)
    {
        var definition = toolDefinitions.SingleOrDefault(tool => tool.Name == call.Name) ??
            throw new McpOperationException("unknown_tool", "The requested AegiNext tool is unavailable.");
        if (call.Arguments.ValueKind != JsonValueKind.Object)
        {
            throw new McpOperationException("invalid_arguments", "Tool arguments must be a JSON object.");
        }
        if (call.Name is "get_job" or "cancel_job")
        {
            return Task.FromResult(ReadJob(call));
        }
        if (definition.ReadOnly)
        {
            return RunAsync(definition, call, token);
        }

        var id = ReadId(call.Arguments, "requestId") ??
            throw new McpOperationException("request_id_required", "Mutations require a unique requestId UUID.");
        var key = (call.ClientId, id);
        var fingerprint = call.Name + "\n" + call.Arguments.GetRawText();
        if (receipts.TryGetValue(key, out var prior))
        {
            if (prior.Fingerprint != fingerprint)
            {
                throw new McpOperationException("request_id_conflict", "That requestId is already used for a different call.");
            }
            return prior.Result;
        }
        var result = RunAsync(definition, call, token);
        receipts.Add(key, new(fingerprint, result));
        if (receipts.Count > 512)
        {
            var oldest = receipts.FirstOrDefault(item => item.Key != key && item.Value.Result.IsCompleted);
            if (oldest.Value is not null)
            {
                receipts.Remove(oldest.Key);
            }
        }
        return result;
    }

    private Task<McpToolResult> RunAsync(McpToolDefinition definition, McpToolCall call, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var session = ResolveSession(definition, call.Arguments);
        VerifyWrite(definition, call.Arguments, session);
        var isLifecycle = McpProjectLifecycleTools.Definitions.Any(tool => tool.Name == call.Name);
        var projectToken = isLifecycle ? CancellationToken.None : projectLifetime.Token;
        if (!definition.LongRunning)
        {
            return ExecuteAsync(definition, call, projectToken, token);
        }
        if (jobs.Count >= 128)
        {
            var finished = jobs.Values.FirstOrDefault(job => job.Completion.IsCompleted);
            if (finished is null)
            {
                throw new McpOperationException("jobs_busy", "Too many MCP jobs are queued or running.");
            }
            jobs.Remove(finished.Id);
            finished.Dispose();
        }
        var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, projectToken);
        var job = new McpDesktopJob(Guid.NewGuid(), call.ClientId, call.Name, source);
        jobs.Add(job.Id, job);
        job.Completion = RunJobAsync(job, definition, call);
        return Task.FromResult(McpToolResult.From(new { jobId = job.Id, instanceId, status = job.Status }));
    }

    private async Task RunJobAsync(McpDesktopJob job, McpToolDefinition definition, McpToolCall call)
    {
        await Task.Yield();
        job.Status = "running";
        try
        {
            job.Result = await ExecuteAsync(definition, call, CancellationToken.None, job.Token);
            job.Status = "completed";
        }
        catch (OperationCanceledException)
        {
            job.Status = "cancelled";
        }
        catch (McpOperationException error)
        {
            job.Error = new(error.Code, error.Message);
            job.Status = "failed";
        }
        catch (Exception error)
        {
            job.Error = new("operation_failed", error.Message);
            job.Status = "failed";
        }
    }

    private McpToolResult ReadJob(McpToolCall call)
    {
        var id = ReadId(call.Arguments, "jobId");
        if (id is null || !jobs.TryGetValue(id.Value, out var job) || job.ClientId != call.ClientId)
        {
            throw new McpOperationException("job_not_found", "That MCP job is unavailable.");
        }
        if (call.Name == "cancel_job" && !job.Completion.IsCompleted)
        {
            job.Cancel();
        }
        var result = McpToolResult.From(new { jobId = job.Id, instanceId, toolName = job.ToolName, status = job.Status, result = job.Result?.Data, error = job.Error });
        return result with { Images = job.Result?.Images, Audio = job.Result?.Audio };
    }

    private async Task<McpToolResult> ExecuteAsync(McpToolDefinition definition, McpToolCall call, CancellationToken projectToken,
        CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, projectToken, token);
        if (!definition.ReadOnly)
        {
            await writes.WaitAsync(cancellation.Token);
        }
        try
        {
            var session = ResolveSession(definition, call.Arguments);
            VerifyWrite(definition, call.Arguments, session);
            var result = await ExecuteToolAsync(session, call, cancellation.Token);
            if (!definition.ReadOnly && session?.McpProjectId is { } projectId &&
                JsonNode.Parse(result.Data.GetRawText()) is JsonObject data &&
                (data["projectId"] is null || data["projectId"]?.ToString() == projectId.ToString()))
            {
                data["projectId"] = projectId;
                data["revision"] = session.TaskInputRevision;
                result = result with { Data = JsonSerializer.SerializeToElement(data) };
            }
            return result;
        }
        finally
        {
            if (!definition.ReadOnly)
            {
                writes.Release();
            }
        }
    }

    private Task<McpToolResult> ExecuteToolAsync(WorkbenchSession? session, McpToolCall call, CancellationToken cancellationToken)
    {
        if (McpMediaTools.Definitions.Any(tool => tool.Name == call.Name))
        {
            return media.ExecuteAsync(session!, call.Name, call.Arguments, cancellationToken);
        }
        if (McpProjectTools.Definitions.Any(tool => tool.Name == call.Name))
        {
            return projects.ExecuteAsync(session!, call.Name, call.Arguments, cancellationToken);
        }
        return lifecycle.ExecuteAsync(session, call.Name, call.Arguments, cancellationToken);
    }

    private WorkbenchSession? ResolveSession(McpToolDefinition definition, JsonElement arguments)
    {
        if (ReadId(arguments, "instanceId") is { } selectedInstance && selectedInstance != instanceId)
        {
            throw new McpOperationException("instance_not_found", "The target AegiNext instance changed.");
        }
        var projectId = ReadId(arguments, "projectId");
        if (projectId is null && definition.SessionOptional)
        {
            return null;
        }
        var session = startup.ProjectSession;
        if (projectId is null || session?.McpProjectId != projectId || session.IsProjectClosingRequested)
        {
            throw new McpOperationException("project_not_open", "The selected project is closing or has changed.");
        }
        return session;
    }

    private static void VerifyWrite(McpToolDefinition definition, JsonElement arguments, WorkbenchSession? session)
    {
        if (definition.ReadOnly || session is null)
        {
            return;
        }
        if (!arguments.TryGetProperty("expectedRevision", out var value) || value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt64(out var revision) || revision < 0)
        {
            throw new McpOperationException("revision_required", "Supply the expectedRevision returned by list_projects or the last write.");
        }
        session.VerifyMcpWrite(revision);
    }

    private static Guid? ReadId(JsonElement input, string key)
    {
        if (!input.TryGetProperty(key, out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || id == Guid.Empty)
        {
            throw new McpOperationException("invalid_arguments", $"{key} must be a valid UUID.");
        }
        return id;
    }

    public async ValueTask DisposeAsync()
    {
        startup.ProjectSessionChanged -= OnProjectChanged;
        if (subscribedSession is not null)
        {
            subscribedSession.McpProjectChanged -= OnProjectChanged;
        }
        await lifetime.CancelAsync();
        await connectionLoop;
        await Task.WhenAll(jobs.Values.Select(job => job.Completion));
        foreach (var job in jobs.Values)
        {
            job.Dispose();
        }
        jobs.Clear();
        projectLifetime.Dispose();
        writes.Dispose();
        lifetime.Dispose();
    }
}
