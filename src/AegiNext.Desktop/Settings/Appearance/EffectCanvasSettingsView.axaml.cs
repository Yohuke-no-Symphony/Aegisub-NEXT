using AegiNext.Desktop.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Settings.Appearance;

public sealed partial class EffectCanvasSettingsView : UserControl
{
    public EffectCanvasSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        var input = this.FindControl<NumericDraftInput>("EffectCanvasGridSpacingInput")!;
        var title = this.FindControl<NumericDragLabel>("EffectCanvasGridSpacingInputTitle")!;
        DataContextChanged += (_, _) => title.CancelDrag();
        PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty && !IsVisible)
            {
                title.CancelDrag();
            }
        };
        input.AddHandler(KeyDownEvent, (_, args) =>
        {
            if (args.Key == Key.Escape && DataContext is EffectCanvasSettingsViewModel model && !input.IsTitleDragging &&
                !input.GetVisualDescendants().OfType<TextPresenter>().Any(p => !string.IsNullOrEmpty(p.PreeditText)))
            {
                model.RestoreSpacing();
                args.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }
}
