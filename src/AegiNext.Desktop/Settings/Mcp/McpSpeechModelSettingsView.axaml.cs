using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Shows the active transcription model and opens the model download dialog.</summary>
public sealed partial class McpSpeechModelSettingsView : UserControl
{
    /// <summary>Loads the offline transcription settings control.</summary>
    public McpSpeechModelSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is McpSpeechModelSettingsViewModel model)
        {
            model.RefreshModelStatus();
            model.RefreshComputeMode();
        }
    }

    private void OnModelSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is McpSpeechModelSettingsViewModel model &&
            sender is ComboBox { SelectedItem: McpSpeechModelChoice choice } &&
            model.ActivateCommand.CanExecute(choice))
        {
            model.ActivateCommand.Execute(choice);
        }
    }

    private async void OnOpenDownloadDialog(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not McpSpeechModelSettingsViewModel model ||
            TopLevel.GetTopLevel(this) is not Window owner ||
            !model.TryOpenDownloadDialog())
        {
            return;
        }

        try
        {
            var dialog = new McpSpeechModelDownloadDialog(model) { RequestedThemeVariant = owner.ActualThemeVariant };
            await dialog.ShowDialog(owner);
        }
        finally
        {
            model.CloseDownloadDialog();
        }
    }
}
