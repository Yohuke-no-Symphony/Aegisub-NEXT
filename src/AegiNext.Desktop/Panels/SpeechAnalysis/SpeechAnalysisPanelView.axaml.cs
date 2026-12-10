using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed partial class SpeechAnalysisPanelView : UserControl, IWorkbenchPanelView
{
    private readonly SpeechAnalysisPanelViewModel viewModel;

    internal SpeechAnalysisPanelView(WorkbenchSession session)
    {
        viewModel = new(session);
        DataContext = viewModel;
        AvaloniaXamlLoader.Load(this);
    }

    public string PanelId => WorkbenchPanelIds.SPEECH_ANALYSIS;

    public void CancelGestures()
    {
    }

    public void FocusInvalidField(string? fieldKey) => this.FindControl<TabControl>("SpeechAnalysisTabs")?.Focus();

    public void Dispose()
    {
        DataContext = null;
        viewModel.Dispose();
    }
}
