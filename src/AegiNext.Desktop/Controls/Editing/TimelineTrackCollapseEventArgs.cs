namespace AegiNext.Desktop.Controls;

/// <summary>Requesting the session to update the folding status of the entire track, without directly modifying the project content or revoking historical data.</summary>
public sealed class TimelineTrackCollapseEventArgs(Guid id, bool isCollapsed) : EventArgs
{
    public Guid Id { get; } = id;
    public bool IsCollapsed { get; } = isCollapsed;
}
