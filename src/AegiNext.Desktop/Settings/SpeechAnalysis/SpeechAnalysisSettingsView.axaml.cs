using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Composes timing and speech model settings and presents the model manager.</summary>
public sealed partial class SpeechAnalysisSettingsView : UserControl
{
    /// <summary>Loads the speech analysis settings page.</summary>
    public SpeechAnalysisSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
    }

    private async void OnManageModels(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SpeechAnalysisSettingsViewModel { Models: { } models } ||
            TopLevel.GetTopLevel(this) is not Window owner || !models.TryOpenDialog())
        {
            return;
        }

        try
        {
            var dialog = new SpeechModelManagerWindow(models) { RequestedThemeVariant = owner.ActualThemeVariant };
            await dialog.ShowDialog(owner);
        }
        finally
        {
            models.CloseDialog();
            (DataContext as SpeechAnalysisSettingsViewModel)?.RefreshModelDevices();
        }
    }
}
