namespace AegiNext.Desktop.Controls;

/// <summary>Subtitle selection for the timeline.</summary>
public sealed class TimelineSelectionEventArgs : EventArgs
{
    /// <summary>Create a selection request.</summary>
    public TimelineSelectionEventArgs(Guid id, IReadOnlyList<Guid>? selectedIds = null)
    {
        Id = id;
        SelectedIds = selectedIds ?? [id];
    }

    public Guid Id { get; }
    public IReadOnlyList<Guid> SelectedIds { get; }
    public bool SelectionAccepted { get; set; } = true;

    /// <summary>Choose to trigger the action based on the upcoming drag gesture. The automatic redirection should be delayed until it is confirmed that no dragging has occurred.</summary>
    public bool DeferAutoSeek { get; init; }
}
