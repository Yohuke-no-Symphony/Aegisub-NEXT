using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Shows the saved recordings and routes waveform seeks to the selected role.</summary>
public sealed partial class VoiceSamplesView : UserControl
{
    /// <summary>Creates the sample list with its own binding scope.</summary>
    public VoiceSamplesView()
    {
        SetValue(DataContextProperty, null, Avalonia.Data.BindingPriority.Style);
        AvaloniaXamlLoader.Load(this);
    }

    private async void OnWaveformTapped(object? sender, TappedEventArgs args)
    {
        if (sender is Border { DataContext: VoiceSampleRow row, Bounds.Width: > 0 } wave &&
            DataContext is VoiceLibraryViewModel model)
        {
            args.Handled = true;
            await model.AuditionAtAsync(row, args.GetPosition(wave).X / wave.Bounds.Width);
        }
    }
}
