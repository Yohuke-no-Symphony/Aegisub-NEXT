using AegiNext.Desktop.Controls;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Panels.Export;

internal sealed partial class ExportPanelView : UserControl, IWorkbenchPanelView
{
    private readonly VideoExportSettingsEditor videoEditor;

    internal ExportPanelView(ExportPanelViewModel viewModel)
    {
        AvaloniaXamlLoader.Load(this);
        videoEditor = this.FindControl<VideoExportSettingsEditor>("VideoSettingsEditor")!;
        DataContext = viewModel;
    }

    public string PanelId => "export";

    /// <inheritdoc />
    public void CancelGestures()
    {
        foreach (var label in this.GetVisualDescendants().OfType<NumericDragLabel>())
        {
            label.CancelDrag();
        }
    }

    /// <inheritdoc />
    public void FocusInvalidField(string? fieldKey)
    {
        if (fieldKey is not null && this.FindControl<Control>(fieldKey) is { } field)
        {
            field.Focus();
        }
        else
        {
            videoEditor.FocusInvalidField(fieldKey ?? "CodecCombo");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        CancelGestures();
        DataContext = null;
    }
}
