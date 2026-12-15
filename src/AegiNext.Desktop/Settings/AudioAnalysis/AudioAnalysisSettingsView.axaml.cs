using AegiNext.Desktop.Controls;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Settings.AudioAnalysis;

/// <summary>Present the analysis parameters, confirm the connection fields, restore them, and protect the input method combination.</summary>
public sealed partial class AudioAnalysisSettingsView : UserControl
{
    /// <summary>Load the independent page and connect it to the local digital draft.</summary>
    public AudioAnalysisSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        foreach (var (name, field) in new[]
                 {
                     ("MaximumWorkersInput", AudioAnalysisSettingsField.MAXIMUM_WORKERS),
                     ("MemoryBudgetInput", AudioAnalysisSettingsField.MEMORY_BUDGET),
                     ("SpectrogramTrackHeightInput", AudioAnalysisSettingsField.SPECTROGRAM_TRACK_HEIGHT),
                     ("WaveformTrackHeightInput", AudioAnalysisSettingsField.WAVEFORM_TRACK_HEIGHT),
                     ("WaveformGainInput", AudioAnalysisSettingsField.WAVEFORM_GAIN),
                     ("SpectrumBrightnessInput", AudioAnalysisSettingsField.SPECTRUM_BRIGHTNESS),
                     ("SpectrumContrastInput", AudioAnalysisSettingsField.SPECTRUM_CONTRAST),
                     ("MinimumFrequencyInput", AudioAnalysisSettingsField.MINIMUM_FREQUENCY),
                     ("MaximumFrequencyInput", AudioAnalysisSettingsField.MAXIMUM_FREQUENCY),
                     ("MinimumDecibelsInput", AudioAnalysisSettingsField.MINIMUM_DECIBELS),
                     ("MaximumDecibelsInput", AudioAnalysisSettingsField.MAXIMUM_DECIBELS)
                 })
        {
            var input = this.FindControl<NumericDraftInput>(name)!;
            var title = this.FindControl<NumericDragLabel>(name + "Title")!;
            var focusRevision = 0L;
            AudioAnalysisSettingsViewModel? dragModel = null;
            title.DragStarted += (_, _) =>
            {
                focusRevision++;
                dragModel = DataContext as AudioAnalysisSettingsViewModel;
            };
            title.DragCompleted += (_, args) =>
            {
                focusRevision++;
                var frozenModel = dragModel;
                dragModel = null;
                if (args.Changed && input.IsEffectivelyVisible && ReferenceEquals(DataContext, frozenModel))
                {
                    frozenModel?.Commit(field);
                }
            };
            title.DragCanceled += (_, _) =>
            {
                focusRevision++;
                dragModel = null;
            };
            DataContextChanged += (_, _) =>
            {
                focusRevision++;
                title.CancelDrag();
            };
            PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty && !IsVisible)
                {
                    title.CancelDrag();
                }
            };
            input.AddHandler(KeyDownEvent, (_, args) =>
            {
                if (DataContext is AudioAnalysisSettingsViewModel model && args.Key is Key.Enter or Key.Escape &&
                    !HasComposition(input))
                {
                    focusRevision++;
                    if (args.Key == Key.Escape)
                    {
                        model.Restore(field);
                    }
                    else
                    {
                        model.Commit(field);
                    }
                    args.Handled = true;
                }
            }, RoutingStrategies.Tunnel);
            input.LostFocus += (_, _) =>
            {
                var revision = ++focusRevision;
                var currentModel = DataContext as AudioAnalysisSettingsViewModel;
                Dispatcher.UIThread.Post(() =>
                {
                    if (revision == focusRevision && !input.IsTitleDragging && !input.IsKeyboardFocusWithin && input.IsEffectivelyVisible &&
                        currentModel is not null && ReferenceEquals(DataContext, currentModel) && !HasComposition(input))
                    {
                        currentModel.Commit(field);
                    }
                }, DispatcherPriority.Background);
            };
        }
    }

    private static bool HasComposition(Control input)
    {
        return input.GetVisualDescendants().OfType<TextPresenter>()
            .Any(presenter => !string.IsNullOrEmpty(presenter.PreeditText));
    }
}
