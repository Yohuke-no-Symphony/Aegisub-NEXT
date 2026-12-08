using AegiNext.Application.Workspace;
using AegiNext.Desktop.Windowing;

namespace AegiNext.Desktop.Settings;

internal sealed record DesktopGlobalWorkspaceState
{
    public DesktopWorkspacePreferences? Preferences { get; init; }
    public Dictionary<string, SavedWindowSize> WindowSizes { get; init; } = new(StringComparer.Ordinal);

    internal static WorkspaceStateStore<DesktopGlobalWorkspaceState> Open(string directory) =>
        new(Path.Combine(directory, "config.user.json"));
}
