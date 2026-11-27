using System.Text.Json;
using AegiNext.Application;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed class McpProjectLifecycleTools(DesktopStartupCoordinator startup)
{
    internal static IReadOnlyList<McpToolDefinition> Definitions { get; } =
    [
        new("project_open", "Open a local AegiNext project or activate the window that already owns it.",
            McpJson.Schema("""
                {"type":"object","properties":{"path":{"type":"string","description":"Absolute .aeginext path."},
                "mode":{"type":"string","enum":["current","new"],"default":"current"},
                "unsavedChanges":{"type":"string","enum":["cancel","save","discard"],"default":"cancel"},
                "openWithoutMedia":{"type":"boolean","default":false}},"required":["path"]}
                """), false, true, LongRunning: true, SessionOptional: true),
        new("project_create", "Create a project in a new directory and open it in the selected editor.",
            McpJson.Schema("""
                {"type":"object","properties":{"name":{"type":"string"},"parentDirectory":{"type":"string","description":"Absolute local directory."},
                "mode":{"type":"string","enum":["current","new"],"default":"current"},
                "unsavedChanges":{"type":"string","enum":["cancel","save","discard"],"default":"cancel"}},
                "required":["name","parentDirectory"]}
                """), false, true, LongRunning: true, SessionOptional: true),
        new("project_activate", "Bring the selected project's editor window to the foreground.",
            McpJson.Schema("""{"type":"object","properties":{}}"""), true),
        new("project_save", "Save the selected project at its current path.",
            McpJson.Schema("""{"type":"object","properties":{}}"""), false, LongRunning: true),
        new("project_save_as", "Save the project at a new local path and continue editing it in the same window.",
            McpJson.Schema("""
                {"type":"object","properties":{"path":{"type":"string","description":"Absolute .aeginext path."},
                "overwrite":{"type":"boolean","default":false}},"required":["path"]}
                """), false, true, LongRunning: true),
        new("project_close", "Close the selected project and return its instance to the welcome window.",
            McpJson.Schema("""
                {"type":"object","properties":{"unsavedChanges":{"type":"string","enum":["cancel","save","discard"],"default":"cancel"}}}
                """), false, true, LongRunning: true)
    ];

    internal async Task<McpToolResult> ExecuteAsync(WorkbenchSession? session, string name, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (name)
        {
            case "project_open":
                return await OpenAsync(session, arguments, cancellationToken);
            case "project_create":
                return await CreateAsync(session, arguments, cancellationToken);
        }
        if (session?.ProjectPath is not { } path)
        {
            throw new McpOperationException("PROJECT_NOT_FOUND", "The selected instance has no open project.");
        }
        switch (name)
        {
            case "project_activate":
                if (!startup.TryActivateProject(path))
                {
                    throw new McpOperationException("PROJECT_UNAVAILABLE", "The editor window cannot be activated.");
                }
                return McpToolResult.From(new { path, activated = true });
            case "project_save":
                return await SaveAsync(session, null, false, cancellationToken);
            case "project_save_as":
                return await SaveAsync(session, ReadProjectPath(arguments), ReadBoolean(arguments, "overwrite"), cancellationToken);
            case "project_close":
                if (startup.MainWindow is not { } window || !ReferenceEquals(window.Session, session) ||
                    !await window.CloseProjectFromMcpAsync(ReadUnsavedChoice(arguments), cancellationToken))
                {
                    throw new McpOperationException("PROJECT_CLOSE_CANCELLED", "The project remains open. Choose how to handle unsaved work.");
                }
                return McpToolResult.From(new { path, closed = true });
            default:
                throw new McpOperationException("UNKNOWN_TOOL", $"Unknown lifecycle tool: {name}");
        }
    }

    private async Task<McpToolResult> OpenAsync(WorkbenchSession? session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var path = ReadProjectPath(arguments);
        var mode = ReadMode(arguments);
        var options = new ProjectOpenOptions(ReadUnsavedChoice(arguments), ReadBoolean(arguments, "openWithoutMedia"));
        if (mode == ProjectOpenMode.NEW)
        {
            if (startup.TryActivateProject(path))
            {
                return ReadLaunchResult(new("alreadyOpen", startup.ProjectSession?.ProjectPath,
                    startup.ProjectSession?.McpProjectId, null));
            }
            return ReadLaunchResult(await ProjectWindowLauncher.OpenAsync(path, options.OpenWithoutMedia, cancellationToken),
                cancellationToken);
        }
        EnsureCurrentTarget(session);
        var result = session is null
            ? await startup.OpenProjectInWelcomeAsync(path, options, cancellationToken)
            : await session.OpenProjectFromMcpAsync(path, options, cancellationToken);
        return ReadResult(result, startup.ProjectSession, path, cancellationToken);
    }

    private async Task<McpToolResult> CreateAsync(WorkbenchSession? session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var request = new ProjectCreationRequest(ReadString(arguments, "name"), ReadString(arguments, "parentDirectory"));
        ProjectCreationService.Validate(request);
        var unsavedChoice = ReadUnsavedChoice(arguments);
        if (ReadMode(arguments) == ProjectOpenMode.NEW)
        {
            return ReadLaunchResult(await ProjectWindowLauncher.CreateAsync(request, cancellationToken), cancellationToken);
        }
        EnsureCurrentTarget(session);
        var result = session is null
            ? await startup.CreateProjectInWelcomeAsync(request, cancellationToken)
            : await session.CreateProjectFromMcpAsync(request, unsavedChoice, cancellationToken);
        return ReadResult(result, startup.ProjectSession, ProjectCreationService.GetProjectPath(request), cancellationToken);
    }

    private void EnsureCurrentTarget(WorkbenchSession? session)
    {
        if (startup.ProjectSession is { } current && !ReferenceEquals(session, current))
        {
            throw new McpOperationException("PROJECT_REQUIRED", "Specify the current project's ID before replacing its window.");
        }
    }

    private static async Task<McpToolResult> SaveAsync(WorkbenchSession session, string? path, bool overwrite,
        CancellationToken cancellationToken)
    {
        if (!await session.SaveProjectFromMcpAsync(path, overwrite, cancellationToken))
        {
            throw new McpOperationException("PROJECT_SAVE_CANCELLED", "The editor could not save the project.");
        }
        return McpToolResult.From(new { path = session.ProjectPath, saved = true });
    }

    private static McpToolResult ReadResult(ProjectOpenResult result, WorkbenchSession? session, string path,
        CancellationToken cancellationToken) => result.Status switch
    {
        ProjectOpenStatus.OPENED => ReadLaunchResult(new("opened", session?.ProjectPath ?? path, session?.McpProjectId, null)),
        ProjectOpenStatus.ALREADY_OPEN => ReadLaunchResult(new("alreadyOpen", path,
            session is not null && session.OwnsProjectFile(path) ? session.McpProjectId : null, null)),
        ProjectOpenStatus.CANCELLED => ReadLaunchResult(new("cancelled", path, null, result.Error?.Message), cancellationToken),
        _ => ReadLaunchResult(new("failed", path, null, result.Error?.Message))
    };

    private static McpToolResult ReadLaunchResult(ProjectWindowLaunchResult result, CancellationToken cancellationToken = default)
    {
        if (result.Status is "opened" or "alreadyOpen")
        {
            return McpToolResult.From(result);
        }
        if (result.Status == "cancelled")
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new McpOperationException("PROJECT_OPEN_CANCELLED",
                "Opening or creating the project was cancelled. Review the current workbench and unsaved changes.");
        }
        throw new McpOperationException("PROJECT_OPEN_FAILED", result.Error ?? "The editor could not open the project.");
    }

    private static string ReadProjectPath(JsonElement arguments)
    {
        var path = ReadString(arguments, "path");
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".aeginext", StringComparison.OrdinalIgnoreCase))
        {
            throw new McpOperationException("INVALID_ARGUMENT", "path must be an absolute local .aeginext path.");
        }
        return path;
    }

    private static ProjectOpenMode ReadMode(JsonElement arguments) => ReadOptionalString(arguments, "mode") switch
    {
        null or "current" => ProjectOpenMode.CURRENT,
        "new" => ProjectOpenMode.NEW,
        _ => throw new McpOperationException("INVALID_ARGUMENT", "mode must be current or new.")
    };

    private static int ReadUnsavedChoice(JsonElement arguments) => ReadOptionalString(arguments, "unsavedChanges") switch
    {
        null or "cancel" => 0,
        "save" => 1,
        "discard" => 2,
        _ => throw new McpOperationException("INVALID_ARGUMENT", "unsavedChanges must be cancel, save, or discard.")
    };

    private static string ReadString(JsonElement arguments, string name) =>
        ReadOptionalString(arguments, name) ?? throw new McpOperationException("INVALID_ARGUMENT", $"{name} is required.");

    private static string? ReadOptionalString(JsonElement arguments, string name)
    {
        if (!arguments.TryGetProperty(name, out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new McpOperationException("INVALID_ARGUMENT", $"{name} must be a nonempty string.");
        }
        return value.GetString();
    }

    private static bool ReadBoolean(JsonElement arguments, string name)
    {
        if (!arguments.TryGetProperty(name, out var value))
        {
            return false;
        }
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new McpOperationException("INVALID_ARGUMENT", $"{name} must be a boolean.");
        }
        return value.GetBoolean();
    }
}
