using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    internal void VerifyMcpWrite(long revision)
    {
        if (closing || closeRequested || IsUpdating || IsProjectBusy)
        {
            throw new McpOperationException("project_busy", "The project is busy or closing.");
        }
        if (HasProjectDrafts || SceneEditing.GestureTarget is not null || ViewModel.Timeline.TimingPreview is not null)
        {
            throw new McpOperationException("pending_draft", "Finish the pending edit in the project window first.");
        }
        if (TaskInputRevision != revision)
        {
            throw new McpOperationException("revision_conflict", "The project changed. Read its current revision and retry.");
        }
    }
}
