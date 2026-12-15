using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace AegiNext.Desktop.Layouts;

internal sealed class WorkbenchDockPanelTemplate : IDataTemplate
{
    /// <inheritdoc />
    public bool Match(object? data)
    {
        return data is WorkbenchDockPanel;
    }

    /// <summary>Return to the fixed View held by the compose, so that the reshelving retains the business state and controls in the draft.</summary>
    public Control? Build(object? data)
    {
        return data is WorkbenchDockPanel panel ? panel.View : null;
    }
}
