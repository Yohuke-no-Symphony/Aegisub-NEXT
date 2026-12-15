using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Controls;

/// <summary>Semantic notifications when the native project render fails, without carrying any controls or native rendering resources.</summary>
public sealed class CanvasRenderingFailedEventArgs : EventArgs
{
    /// <summary>Record the project to which the failure belongs, the project time, and the original exception.</summary>
    public CanvasRenderingFailedEventArgs(Guid projectId, MediaTime position, Exception error)
    {
        ProjectId = projectId;
        Position = position;
        Error = error;
    }

    public Guid ProjectId { get; }
    public MediaTime Position { get; }
    public Exception Error { get; }
}
