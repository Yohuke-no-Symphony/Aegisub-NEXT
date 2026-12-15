using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

/// <summary>The pure anchor selection and modifier keys emitted by the nine-grid.</summary>
public sealed class AnchorPresetSelectionEventArgs(ScenePoint anchor, bool setPivot, bool resetOffset) : EventArgs
{
    public ScenePoint Anchor { get; } = anchor;
    public bool SetPivot { get; } = setPivot;
    public bool ResetOffset { get; } = resetOffset;
}
