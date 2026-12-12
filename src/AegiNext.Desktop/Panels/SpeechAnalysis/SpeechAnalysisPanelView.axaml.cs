using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Workspace;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed partial class SpeechAnalysisPanelView : UserControl, IWorkbenchPanelView
{
    private readonly SpeechAnalysisPanelViewModel viewModel;
    private bool disposed;

    internal SpeechAnalysisPanelView(WorkbenchSession session, Window? mainWindow = null,
        Action<Window>? registerWindow = null)
    {
        viewModel = new(session, ShowErrorAsync);
        DataContext = viewModel;
        AvaloniaXamlLoader.Load(this);

        async Task ShowErrorAsync(string message, CancellationToken cancellationToken)
        {
            if (disposed || session.IsClosing || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            const string TITLE_KEY = "Layout.speechAnalysis";
            var owner = TopLevel.GetTopLevel(this) is Window { IsVisible: true } host ? host : mainWindow;
            try
            {
                if (owner is { IsVisible: true })
                {
                    await ShowMessageBox.Common(new()
                    {
                        Owner = owner,
                        RegisterWindow = registerWindow,
                        TitleProvider = () => Localization.Get(TITLE_KEY),
                        Detail = message,
                        IconKind = MessageBoxIcon.ERROR,
                        CancellationToken = cancellationToken
                    });
                }
                else if (mainWindow is null)
                {
                    await session.PresentOperationErrorAsync(TITLE_KEY, message, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    public string PanelId => WorkbenchPanelIds.SPEECH_ANALYSIS;

    public void CancelGestures()
    {
    }

    public void FocusInvalidField(string? fieldKey) => this.FindControl<TabControl>("SpeechAnalysisTabs")?.Focus();

    public void Dispose()
    {
        disposed = true;
        DataContext = null;
        viewModel.Dispose();
    }
}
