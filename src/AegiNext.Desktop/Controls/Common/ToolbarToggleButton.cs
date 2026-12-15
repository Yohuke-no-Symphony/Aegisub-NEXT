using Avalonia.Controls.Primitives;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>The workbench allows for the use of toolbar switches with square-shaped themes. The content, commands, and status are provided by the user.</summary>
public sealed class ToolbarToggleButton : ToggleButton
{
    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ToolbarToggleButton);
}
