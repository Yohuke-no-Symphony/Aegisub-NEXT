using AegiNext.Application.Tasks;
using AegiNext.Core.Projects;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Workspace;

internal sealed class McpPreparedProjectEditTask(WorkbenchSession session, string taskName, string undoLabel,
    Func<CancellationToken, Task<ProjectDocument>> prepare, ProjectDocument source, long revision)
    : ProjectWorkflowTask<ProjectDocument>(session)
{
    public override string Name => taskName;

    protected override async Task<ProjectDocument> ExecuteResultAsync(AegiTaskExecutionContext context)
    {
        EnsureCurrent();
        var prepared = await prepare(context.CancellationToken);
        using var editLease = context.AcquireEditLease();
        EnsureCurrent();
        context.EnterCommit();
        Session.Editor.Apply(undoLabel, _ => prepared);
        return Session.DocumentSnapshot;
    }

    private void EnsureCurrent()
    {
        if (!Session.IsMcpProjectInputCurrent(source, revision))
        {
            throw new McpOperationException("project_changed", "The project or its active edits changed. Read current project data and retry.");
        }
    }
}
