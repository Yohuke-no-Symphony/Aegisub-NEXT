using AegiNext.Application;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private ProjectFileLease? projectFileLease;

    internal Func<Task<bool>>? PrepareProjectReplacementAsync { get; set; }
    internal Guid? McpProjectId { get; private set; }
    internal bool IsProjectClosingRequested => closeRequested || closing;
    internal event EventHandler? McpProjectChanged;
    internal Func<string, CancellationToken, Task<bool>>? ActivateOpenProjectAsync { get; set; }

    internal bool OwnsProjectFile(string path) =>
        projectFileLease?.Key == ProjectFileLease.GetKey(path);

    internal bool OwnsProjectFile(ProjectFileLease lease) => ReferenceEquals(projectFileLease, lease);

    internal ProjectFileLease? TryAcquireProjectFile(string path) =>
        ProjectFileLease.TryAcquire(applicationContext.PreferencesStore.DirectoryPath, path);

    internal void AcceptProjectFile(ProjectFileLease lease, bool replaceProject)
    {
        var previous = projectFileLease;
        projectFileLease = lease;
        if (replaceProject || McpProjectId is null)
        {
            McpProjectId = Guid.NewGuid();
        }
        previous?.Dispose();
        McpProjectChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void ReleaseProjectFile()
    {
        projectFileLease?.Dispose();
        projectFileLease = null;
        if (McpProjectId is not null)
        {
            McpProjectId = null;
            McpProjectChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal Task<ProjectOpenResult> OpenProjectFromMcpAsync(string path, ProjectOpenOptions options,
        CancellationToken cancellationToken) => workflow.OpenProjectAsync(path, cancellationToken, options);

    internal Task<ProjectOpenResult> CreateProjectFromMcpAsync(ProjectCreationRequest request, int unsavedChoice,
        CancellationToken cancellationToken) => workflow.CreateProjectFromMcpAsync(request, unsavedChoice, cancellationToken);

    internal Task<bool> SaveProjectFromMcpAsync(string? destination, bool overwrite,
        CancellationToken cancellationToken) => workflow.SaveProjectFromMcpAsync(destination, overwrite, cancellationToken);
}
