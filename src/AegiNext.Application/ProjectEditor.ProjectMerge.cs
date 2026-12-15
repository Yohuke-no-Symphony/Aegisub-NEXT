namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Merge multiple projects with prepared resources as independent copies into the current snapshot. Only one undo transaction is generated for a successful batch operation.</summary>
    public ProjectMergeResult MergeProjects(IReadOnlyList<ProjectMergeSource> sources)
    {
        ProjectMergeResult? result = null;
        Apply("Merge projects", document =>
        {
            result = ProjectEditingOperations.MergeProjects(document, sources);
            return result.Document;
        });
        return result! with { Document = Snapshot };
    }
}
