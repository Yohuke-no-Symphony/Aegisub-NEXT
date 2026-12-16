using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Shows the selected extractor and the local model versions for a character.</summary>
public sealed partial class VoiceModelsView : UserControl
{
    /// <summary>Creates the model list with its own binding scope.</summary>
    public VoiceModelsView()
    {
        SetValue(DataContextProperty, null, Avalonia.Data.BindingPriority.Style);
        AvaloniaXamlLoader.Load(this);
    }

    private async void OnDetails(object? sender, RoutedEventArgs args)
    {
        if (sender is Control { DataContext: VoiceModelRow row } && TopLevel.GetTopLevel(this) is Window window)
        {
            var dialog = new VoiceModelDetailsWindow(row) { RequestedThemeVariant = window.ActualThemeVariant };
            await dialog.ShowDialog(window);
        }
    }
}
