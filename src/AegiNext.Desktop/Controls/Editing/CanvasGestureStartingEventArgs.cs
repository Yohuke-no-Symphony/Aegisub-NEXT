namespace AegiNext.Desktop.Controls;

/// <summary>Before starting the gesture, verify and fix the target. If the draft is invalid, you can cancel the gesture.</summary>
public sealed class CanvasGestureStartingEventArgs : EventArgs
{
    public bool Cancel { get; set; }
}
