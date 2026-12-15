using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>Use the checkbox for the compact segmented theme of the workbench; grouping, content, and selected status are provided by the user.</summary>
public sealed class SegmentedRadioButton : RadioButton
{
    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(SegmentedRadioButton);
}
