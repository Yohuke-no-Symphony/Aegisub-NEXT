using System.Collections.Immutable;
using System.ComponentModel;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Rendering;
using AegiNext.Desktop.Windowing;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace AegiNext.Desktop.EffectLibrary.Effects;

/// <summary>Adapting the switching between multiple selections and editing of drafts on the effect page.</summary>
public sealed partial class EffectScriptLibraryView : UserControl, IDisposable, IAsyncDisposable, IWorkbenchLocalKeyboardTarget
{
    private EffectScriptLibraryViewModel? model;
    private bool synchronizingSelection;

    /// <summary>Isolate the parent context, and synchronize the selected items in the local list using a stable identifier.</summary>
    public EffectScriptLibraryView() : this(null)
    {
    }

    internal EffectScriptLibraryView(Func<IEffectScriptPreviewRenderer>? createRenderer,
        Action<Action>? postDrain = null, TimeProvider? timeProvider = null, TimeSpan? debounce = null)
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        this.FindControl<LibraryBrowser>("Browser")!.SearchChanged += SynchronizeSelection;
        previewPresenter = this.FindControl<VideoFramePresenter>("EffectPreviewFrame")!;
        previewViewport = this.FindControl<PreviewViewportControl>("EffectPreviewViewport")!;
        previewSlider = this.FindControl<Slider>("EffectPreviewPositionSlider")!;
        previewStylePicker = this.FindControl<ComboBox>("EffectPreviewStyleInput")!;
        postPreviewDrain = postDrain ?? (action => Dispatcher.UIThread.Post(action));
        preview = new(QueuePreviewUpdate, createRenderer, timeProvider, debounce);
        this.FindControl<EffectScriptParameterEditor>("PreviewParameterEditor")!.CommitRequested += (_, _) => model?.CommitPreviewParameters();
        InitializePreviewEvents();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs args)
    {
        if (!previewDisposed)
        {
            ChangeModel();
        }
    }

    private void ChangeModel()
    {
        if (model is not null)
        {
            model.PropertyChanged -= ModelChanged;
            model.FinishVisualInput = null;
            model.ReloadVisualDraft = null;
            model.FlushVisualAsync = null;
        }

        model = DataContext as EffectScriptLibraryViewModel;
        if (model is not null)
        {
            model.PropertyChanged += ModelChanged;
            model.FinishVisualInput = FinishVisualInput;
            model.ReloadVisualDraft = ReloadVisualDraft;
            model.FlushVisualAsync = FlushVisualAsync;
        }
        SynchronizeSelection();
        UpdateVisualHost();
        ChangePreviewModel();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EffectScriptLibraryViewModel.Effects) or nameof(EffectScriptLibraryViewModel.SelectedIds) or
            nameof(EffectScriptLibraryViewModel.SelectedEffect) or nameof(EffectScriptLibraryViewModel.IsBuiltInPage))
        {
            SynchronizeSelection();
        }
        if (e.PropertyName == nameof(EffectScriptLibraryViewModel.IsVisualMode))
        {
            UpdateVisualHost();
            RefreshPreviewVisibility();
        }
        PreviewModelChanged(e);
    }

    private async void SelectSource(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (model is not null)
        {
            await model.SelectBuiltInPageAsync(sender == this.FindControl<Button>("BuiltInScripts"));
        }
    }

    private async void SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (synchronizingSelection || model is null)
        {
            return;
        }

        var list = this.FindControl<ListBox>("EffectScriptList")!;
        var ids = list.Selection.SelectedItems.OfType<EffectScriptLibraryItem>().Select(item => item.Id).ToArray();
        var primary = e.AddedItems.OfType<EffectScriptLibraryItem>().LastOrDefault()?.Id ??
            (model.SelectedEffect is { } current && ids.Contains(current.Id) ? current.Id : ids.Cast<Guid?>().FirstOrDefault());
        var currentModel = model;
        SynchronizeSelection();
        try
        {
            await currentModel.SelectEffectsAsync(primary, ids);
        }
        finally
        {
            if (ReferenceEquals(model, currentModel))
            {
                SynchronizeSelection();
            }
        }
    }

    private void SynchronizeSelection()
    {
        if (synchronizingSelection || model is null)
        {
            return;
        }

        synchronizingSelection = true;
        try
        {
            this.FindControl<LibraryBrowser>("Browser")!.Synchronize(
                this.FindControl<ListBox>("EffectScriptList")!, model.Effects, model.SelectedIds, model.SelectedEffect?.Id,
                item => item.Name, model.IsBuiltInPage);
        }
        finally
        {
            synchronizingSelection = false;
        }
    }
}
