using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using AegiNext.Mcp.Protocol;
using ModelContextProtocol.Protocol;

namespace AegiNext.Mcp;

internal sealed class McpBroker(McpProfile profile)
{
    private readonly ConcurrentDictionary<McpPipeConnection, McpDesktopPeer> peers = new();
    private readonly ConcurrentDictionary<McpPipeConnection, Task> connections = new();
    private readonly McpClientStore clients = new(profile);
    private readonly SemaphoreSlim settingsGate = new(1, 1);
    private McpPreferences preferences = new();
    private WebApplication? endpoint;
    private string? startupError;
    private string? listenerError;
    private DateTime settingsWriteTime;
    private long lastDesktopActivity = Stopwatch.GetTimestamp();
    private int previouslyRegistered;

    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await InitializeAsync(lifetime.Token).ConfigureAwait(false);
        var accepting = AcceptConnectionsAsync(lifetime.Token);
        var watching = WatchAsync(lifetime.Token);
        try
        {
            await await Task.WhenAny(accepting, watching).ConfigureAwait(false);
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(accepting, watching).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
            }
            var subscribers = connections.Keys.ToArray();
            await Task.WhenAll(subscribers.Select(pipe => pipe.DisposeAsync().AsTask())).ConfigureAwait(false);
            await Task.WhenAll(connections.Values.ToArray()).ConfigureAwait(false);
            if (endpoint is not null)
            {
                await CloseEndpointAsync(endpoint).ConfigureAwait(false);
            }
        }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        try
        {
            preferences = await McpSettingsFile.ReadAsync(profile, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or McpOperationException)
        {
            startupError = error.Message;
        }
        settingsWriteTime = File.GetLastWriteTimeUtc(profile.SettingsPath);
        try
        {
            await clients.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            startupError = error.Message;
        }
        if (preferences.Enabled)
        {
            try
            {
                endpoint = await McpHttpEndpoint.StartAsync(this, clients, preferences.Port, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException error)
            {
                listenerError = error.Message;
            }
        }
    }

    private async Task WatchAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            await ReloadSettingsAsync(cancellationToken).ConfigureAwait(false);
            if (!peers.IsEmpty)
            {
                Volatile.Write(ref lastDesktopActivity, Stopwatch.GetTimestamp());
                continue;
            }
            var grace = Volatile.Read(ref previouslyRegistered) == 0 ? 12 : 2;
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref lastDesktopActivity)) >= TimeSpan.FromSeconds(grace))
            {
                return;
            }
        }
    }

    private async Task AcceptConnectionsAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var listener = new NamedPipeServerStream(profile.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await listener.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await listener.DisposeAsync().ConfigureAwait(false);
                throw;
            }
            var pipe = new McpPipeConnection(listener, HandleAsync);
            connections.TryAdd(pipe, pipe.Completion);
            _ = ObserveConnectionAsync(pipe);
        }
    }

    private async Task ObserveConnectionAsync(McpPipeConnection pipe)
    {
        try
        {
            await pipe.Completion.ConfigureAwait(false);
        }
        finally
        {
            peers.TryRemove(pipe, out _);
            Volatile.Write(ref lastDesktopActivity, Stopwatch.GetTimestamp());
            connections.TryRemove(pipe, out _);
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    internal IList<Tool> GetToolCatalog()
    {
        var available = peers.Values.FirstOrDefault()?.Tools ?? [];
        return McpBrokerTools.BUILT_INS.Select(definition => McpBrokerTools.ToTool(definition, builtIn: true))
            .Concat(available.Select(definition => McpBrokerTools.ToTool(definition, builtIn: false))).ToArray();
    }

    internal bool IsHttpEnabled(int port) => Volatile.Read(ref preferences) is { Enabled: true } current && current.Port == port;

    internal async Task<McpToolResult> CallToolAsync(McpToolCall call, CancellationToken cancellationToken)
    {
        if (call.Name == "list_projects")
        {
            await RefreshRegistrationsAsync(cancellationToken).ConfigureAwait(false);
            var instances = peers.Values.Select(peer => peer.Registration).OrderBy(value => value.InstanceId).ToArray();
            return McpToolResult.From(new
            {
                projects = instances.Where(value => value.Project is not null).Select(value => value.Project),
                instances = instances.Select(value => new { value.InstanceId, projectId = value.Project?.ProjectId })
            });
        }
        if (call.Name == "get_timing_requirements")
        {
            return McpToolResult.From(new { timingRequirements = Volatile.Read(ref preferences).TimingRequirements });
        }

        var projectId = McpBrokerTools.OptionalId(call.Arguments, "projectId");
        var instanceId = McpBrokerTools.OptionalId(call.Arguments, "instanceId");
        if (projectId is null && instanceId is null)
        {
            throw new McpOperationException("project_required", "Call list_projects and supply the exact projectId or supported instanceId.");
        }
        var peer = FindPeer(projectId, instanceId);
        if (peer is null)
        {
            await RefreshRegistrationsAsync(cancellationToken).ConfigureAwait(false);
            peer = FindPeer(projectId, instanceId);
        }
        if (peer is null)
        {
            throw new McpOperationException("project_not_open", "The selected AegiNext project or instance is no longer open.");
        }
        var result = await peer.Connection.CallAsync<McpToolResult>("call_tool", call, cancellationToken).ConfigureAwait(false);
        var resultTool = call.Name;
        if (call.Name == "get_job" && result.Data.TryGetProperty("toolName", out var jobTool))
        {
            resultTool = jobTool.GetString() ?? call.Name;
        }
        if (resultTool is "get_timing_result" or "run_timing_analysis" or "apply_timing_result" or "transcribe_clip" or
            "run_speaker_analysis" or "get_speaker_result" or "get_speaker_evidence" or "get_speaker_audio" or "apply_speaker_result")
        {
            if (JsonNode.Parse(result.Data.GetRawText()) is JsonObject data)
            {
                data["timingRequirements"] = Volatile.Read(ref preferences).TimingRequirements;
                result = result with { Data = JsonSerializer.SerializeToElement(data) };
            }
        }
        return result;
    }

    private McpDesktopPeer? FindPeer(Guid? projectId, Guid? instanceId) => peers.Values.FirstOrDefault(peer =>
        (!projectId.HasValue || peer.Registration.Project?.ProjectId == projectId) &&
        (!instanceId.HasValue || peer.Registration.InstanceId == instanceId));

    private async Task RefreshRegistrationsAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(peers.Values.Select(async peer =>
        {
            try
            {
                peer.Registration = await peer.Connection.CallAsync<McpRegistration>("get_registration", cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or McpOperationException or ObjectDisposedException)
            {
            }
        })).ConfigureAwait(false);
    }

    private async Task<object?> HandleAsync(McpPipeConnection pipe, string method, JsonElement data, CancellationToken cancellationToken)
    {
        if (method == "hello")
        {
            var hello = Read<McpDesktopHello>(data);
            if (hello.Registration.Version != McpProfile.PIPE_VERSION)
            {
                throw new McpOperationException("version_mismatch", "The local MCP broker and desktop versions differ.");
            }
            peers.TryAdd(pipe, new(pipe, hello));
            Volatile.Write(ref previouslyRegistered, 1);
            Volatile.Write(ref lastDesktopActivity, Stopwatch.GetTimestamp());
            return true;
        }
        if (!peers.TryGetValue(pipe, out var peer))
        {
            throw new McpOperationException("unauthorized", "The local AegiNext instance has not registered.");
        }

        switch (method)
        {
            case "update_registration":
                var registration = Read<McpRegistration>(data);
                if (registration.InstanceId != peer.Registration.InstanceId)
                {
                    throw new McpOperationException("invalid_instance", "The local AegiNext registration is invalid.");
                }
                peer.Registration = registration;
                return true;
            case "find_project_owner":
                return await FindProjectOwnerAsync(pipe, Read<McpActivation>(data), cancellationToken).ConfigureAwait(false);
            case "activate_project":
                return await ActivateProjectAsync(pipe, Read<McpActivation>(data), cancellationToken).ConfigureAwait(false);
            case "get_status":
                return await GetStatusAsync(cancellationToken).ConfigureAwait(false);
            case "save_settings":
                var change = Read<McpPreferencesChange>(data);
                return await SavePreferencesAsync(change, cancellationToken).ConfigureAwait(false);
            case "register_client":
                await clients.RegisterAsync(Read<McpClientCredential>(data), cancellationToken).ConfigureAwait(false);
                return await GetStatusAsync(cancellationToken).ConfigureAwait(false);
            case "revoke_client":
                await clients.RevokeAsync(Read<string>(data), cancellationToken).ConfigureAwait(false);
                return await GetStatusAsync(cancellationToken).ConfigureAwait(false);
            default:
                throw new McpOperationException("unknown_method", "Unknown local MCP method.");
        }
    }

    private async Task<int> FindProjectOwnerAsync(McpPipeConnection source, McpActivation request, CancellationToken cancellationToken)
    {
        foreach (var candidate in peers.Values.Where(peer => peer.Connection != source && peer.Registration.Project?.Path is not null))
        {
            try
            {
                if (await candidate.Connection.CallAsync<bool>("owns_project", request, cancellationToken).ConfigureAwait(false))
                {
                    return candidate.Registration.ProcessId;
                }
            }
            catch (IOException)
            {
            }
        }
        return 0;
    }

    private async Task<bool> ActivateProjectAsync(McpPipeConnection source, McpActivation request, CancellationToken cancellationToken)
    {
        var candidates = peers.Values.Where(peer => peer.Connection != source && peer.Registration.Project?.Path is not null &&
            (!request.ProcessId.HasValue || request.ProcessId == peer.Registration.ProcessId));
        foreach (var candidate in candidates)
        {
            try
            {
                if (await candidate.Connection.CallAsync<bool>("activate_project", request, cancellationToken).ConfigureAwait(false))
                {
                    return true;
                }
            }
            catch (IOException)
            {
            }
        }
        return false;
    }

    private McpServiceStatus Status() => new(preferences, endpoint is not null, listenerError ?? startupError, clients.GetClients());

    private async Task<McpServiceStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        await settingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Status();
        }
        finally
        {
            settingsGate.Release();
        }
    }

    private async Task<McpServiceStatus> SavePreferencesAsync(McpPreferencesChange change, CancellationToken cancellationToken)
    {
        await settingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (change.Expected != preferences)
            {
                throw new McpOperationException("settings_conflict", "MCP settings changed in another window. Review the current settings and retry.");
            }
            return await ApplyPreferencesAsync(change.Value, persist: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            settingsGate.Release();
        }
    }

    private async Task ReloadSettingsAsync(CancellationToken cancellationToken)
    {
        await settingsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var stamp = File.GetLastWriteTimeUtc(profile.SettingsPath);
            if (stamp == settingsWriteTime)
            {
                return;
            }
            settingsWriteTime = stamp;
            try
            {
                var next = await McpSettingsFile.ReadAsync(profile, cancellationToken).ConfigureAwait(false);
                await ApplyPreferencesAsync(next, persist: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or McpOperationException)
            {
                listenerError = error.Message;
            }
        }
        finally
        {
            settingsGate.Release();
        }
    }

    private async Task<McpServiceStatus> ApplyPreferencesAsync(McpPreferences next, bool persist, CancellationToken cancellationToken)
    {
        next.Validate();
        WebApplication? candidate = null;
        if (next.Enabled && (next.Port != preferences.Port || endpoint is null))
        {
            try
            {
                candidate = await McpHttpEndpoint.StartAsync(this, clients, next.Port, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException error)
            {
                throw new McpOperationException("port_unavailable", error.Message);
            }
        }
        try
        {
            if (persist)
            {
                await McpSettingsFile.WriteAsync(profile, next, cancellationToken).ConfigureAwait(false);
                settingsWriteTime = File.GetLastWriteTimeUtc(profile.SettingsPath);
            }
        }
        catch
        {
            if (candidate is not null)
            {
                await CloseEndpointAsync(candidate).ConfigureAwait(false);
            }
            throw;
        }
        Volatile.Write(ref preferences, next);
        if (candidate is not null || !next.Enabled)
        {
            var previous = endpoint;
            endpoint = candidate;
            if (previous is not null)
            {
                await CloseEndpointAsync(previous).ConfigureAwait(false);
            }
        }
        startupError = null;
        listenerError = null;
        return Status();
    }

    private static async Task CloseEndpointAsync(WebApplication application)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await application.StopAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
        }
        finally
        {
            await application.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static T Read<T>(JsonElement value) => value.Deserialize<T>(McpJson.Options)
        ?? throw new McpOperationException("invalid_arguments", "The local MCP message was invalid.");
}
