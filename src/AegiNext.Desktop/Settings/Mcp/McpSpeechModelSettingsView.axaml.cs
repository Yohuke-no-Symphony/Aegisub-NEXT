using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.Settings.Mcp;

/// <summary>Shows model status and connects file selection to local model import.</summary>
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
        (DataContext as McpSpeechModelSettingsViewModel)?.RefreshModelStatus();
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not McpSpeechModelSettingsViewModel model ||
            TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage)
        {
            return;
        }

        try
        {
            var files = await storage.OpenFilePickerAsync(new()
            {
                Title = Localization.Get("Settings.McpSpeechImport"),
                AllowMultiple = false,
                FileTypeFilter = [new(Localization.Get("Settings.McpSpeechFile")) { Patterns = ["*.bin"] }]
            });
            if (ReferenceEquals(DataContext, model) && files.FirstOrDefault() is { } file)
            {
                var path = file.TryGetLocalPath() ?? throw new NotSupportedException(Localization.Get("Preview.LocalFile"));
                await model.ImportAsync(path);
            }
        }
        catch (Exception exception)
        {
            model.ShowImportError(exception);
        }
    }
}
