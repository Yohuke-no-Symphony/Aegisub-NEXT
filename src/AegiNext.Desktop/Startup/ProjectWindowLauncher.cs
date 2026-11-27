using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using AegiNext.Application;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Startup;

internal static class ProjectWindowLauncher
{
    internal static void Open(string path)
    {
        using var process = Start(["--open-project", path]);
    }

    internal static Task<ProjectWindowLaunchResult> OpenAsync(string path, bool openWithoutMedia,
        CancellationToken cancellationToken) => StartWithResponseAsync(["--open-project", path], openWithoutMedia, cancellationToken);

    internal static Task<ProjectWindowLaunchResult> CreateAsync(ProjectCreationRequest request,
        CancellationToken cancellationToken) => StartWithResponseAsync(
        ["--create-project-window", request.Name, request.ParentDirectory], null, cancellationToken);

    private static async Task<ProjectWindowLaunchResult> StartWithResponseAsync(string[] arguments, bool? openWithoutMedia,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = "aegn-project-" + Guid.NewGuid().ToString("N");
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var process = Start(openWithoutMedia is { } value
            ? [.. arguments, "--project-launch-response", name, "--open-without-media", value.ToString()]
            : [.. arguments, "--project-launch-response", name]);
        using var completion = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var cancellationSignal = Task.CompletedTask;
        try
        {
            var connected = pipe.WaitForConnectionAsync(completion.Token);
            await Task.WhenAny(connected, process.WaitForExitAsync(completion.Token)).ConfigureAwait(false);
            completion.Token.ThrowIfCancellationRequested();
            if (!pipe.IsConnected)
            {
                throw new IOException("The new editor closed before opening the project.");
            }

            await connected.ConfigureAwait(false);
            cancellationSignal = ForwardCancellationAsync(pipe, cancellationToken, completion.Token);
            return await JsonSerializer.DeserializeAsync<ProjectWindowLaunchResult>(pipe, McpJson.Options, completion.Token)
                       .ConfigureAwait(false) ?? throw new IOException("The new editor returned an empty startup result.");
        }
        catch (OperationCanceledException) when (completion.IsCancellationRequested)
        {
            throw new TimeoutException("The new editor did not finish opening the project.");
        }
        finally
        {
            await completion.CancelAsync().ConfigureAwait(false);
            await cancellationSignal.ConfigureAwait(false);
        }
    }

    private static async Task ForwardCancellationAsync(PipeStream pipe, CancellationToken request, CancellationToken lifetime)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(request, lifetime);
        await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!request.IsCancellationRequested || lifetime.IsCancellationRequested)
        {
            return;
        }
        try
        {
            await pipe.WriteAsync(new byte[] { 1 }, lifetime).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
        }
    }

    internal static async Task<ProjectWindowLaunchResult?> OpenWithResponseAsync(string name,
        Func<CancellationToken, Task<ProjectWindowLaunchResult>> open, CancellationToken cancellationToken)
    {
        await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await pipe.ConnectAsync(timeout.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Project window startup request could not be received: {0}", error.Message);
            return null;
        }
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopReading = new CancellationTokenSource();
        var reading = ReceiveCancellationAsync(pipe, operation, stopReading.Token);
        try
        {
            var result = await open(operation.Token);
            try
            {
                using var sendTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await JsonSerializer.SerializeAsync(pipe, result, McpJson.Options, sendTimeout.Token);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException)
            {
                Trace.TraceWarning("Project window startup result could not be delivered: {0}", error.Message);
            }
            return result;
        }
        finally
        {
            await stopReading.CancelAsync();
            await reading;
        }
    }

    private static async Task ReceiveCancellationAsync(PipeStream pipe, CancellationTokenSource operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await pipe.ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (IOException)
        {
        }
        await operation.CancelAsync().ConfigureAwait(false);
    }

    private static Process Start(string[] arguments)
    {
        var executableName = OperatingSystem.IsWindows() ? "aegi-next.exe" : "aegi-next";
        var executable = Path.Combine(AppContext.BaseDirectory, executableName);
        var start = new ProcessStartInfo
        {
            FileName = executable,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false
        };
        if (!File.Exists(executable) && Environment.ProcessPath is { } host &&
            Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.FileName = host;
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        }
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        return Process.Start(start) ?? throw new IOException("The new editor process could not be started.");
    }
}
