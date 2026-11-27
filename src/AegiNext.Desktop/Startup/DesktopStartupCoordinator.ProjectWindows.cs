using AegiNext.Application;
using AegiNext.Desktop.Windowing;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;

namespace AegiNext.Desktop.Startup;

internal sealed partial class DesktopStartupCoordinator
{
    internal WorkbenchSession? ProjectSession => MainWindow?.Session;
    internal event EventHandler? ProjectSessionChanged;
    internal Func<string, CancellationToken, Task<bool>>? ActivateProjectInOtherInstanceAsync { get; set; }

    internal bool OwnsProject(string path) => MainWindow is { Session: { IsProjectClosingRequested: false } session } &&
        session.OwnsProjectFile(path);

    internal bool TryActivateProject(string path)
    {
        if (MainWindow is not { } window || !OwnsProject(path))
        {
            return false;
        }
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
        return true;
    }

    internal static void AllowMcpForegroundActivation(int processId)
    {
        if (OperatingSystem.IsWindows() && processId > 0)
        {
            _ = WindowsNativeMethods.AllowSetForegroundWindow((uint)processId);
        }
    }

    internal Task<ProjectOpenResult> OpenProjectInWelcomeAsync(string path, ProjectOpenOptions options,
        CancellationToken cancellationToken) => BeginOpen(false, path, options: options, cancellationToken: cancellationToken);

    internal Task<ProjectOpenResult> CreateProjectInWelcomeAsync(ProjectCreationRequest request,
        CancellationToken cancellationToken) => BeginOpen(true, null, creation: request, cancellationToken: cancellationToken);

    private WorkbenchSession CreateOpeningSession()
    {
        var session = sessionFactory(dialogs, context);
        session.ActivateOpenProjectAsync = ActivateOpenProjectAsync;
        return session;
    }

    private async Task<bool> ActivateOpenProjectAsync(string path, CancellationToken cancellationToken)
    {
        if (TryActivateProject(path))
        {
            return true;
        }
        if (ActivateProjectInOtherInstanceAsync is not { } activate)
        {
            return false;
        }

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        wait.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            while (!wait.IsCancellationRequested)
            {
                if (await activate(path, wait.Token))
                {
                    return true;
                }
                await Task.Delay(125, wait.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        return false;
    }

    private async Task OpenStartupProjectAsync(ProjectWindowStartRequest request)
    {
        var options = request.OpenWithoutMedia is { } openWithoutMedia ? new ProjectOpenOptions(0, openWithoutMedia) : null;
        async Task<ProjectWindowLaunchResult> OpenAsync(CancellationToken token)
        {
            var result = await BeginOpen(request.Creation is not null, request.Path, request.Creation, options, token);
            return new(
                result.Status switch
                {
                    ProjectOpenStatus.OPENED => "opened",
                    ProjectOpenStatus.ALREADY_OPEN => "alreadyOpen",
                    ProjectOpenStatus.CANCELLED => "cancelled",
                    _ => "failed"
                },
                ProjectSession?.ProjectPath ?? request.Path, ProjectSession?.McpProjectId, result.Error?.Message);
        }
        var result = request.ResponsePipe is { } pipe
            ? await ProjectWindowLauncher.OpenWithResponseAsync(pipe, OpenAsync, cancellation.Token)
            : await OpenAsync(cancellation.Token);
        if (result?.Status == "alreadyOpen" || request.ResponsePipe is not null && result?.Status != "opened")
        {
            await RequestShutdownAsync();
        }
    }
}
