using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>The workbench allows for the use of collapsible areas for compactly organized topics. The expanded state is maintained by the consumer.</summary>
public sealed class PropertySection : Expander
{
    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(PropertySection);
}
