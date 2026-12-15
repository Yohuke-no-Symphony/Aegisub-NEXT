namespace AegiNext.Application;

/// <summary>Distinguish between changes in project content and changes in save points in editor events.</summary>
public sealed class ProjectEditorChangedEventArgs(ProjectEditorChangeKind kind) : EventArgs
{
    public ProjectEditorChangeKind Kind { get; } = kind;
}
