using System.ComponentModel;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Rendering;
using AegiNext.Rendering.Fonts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.EffectLibrary.Styles;

/// <summary>Confirm the font style, alignment, and focus adaptation on the layout page.</summary>
public sealed partial class StyleLibraryView : UserControl, IDisposable
{
    private StyleLibraryViewModel? model;
    private bool synchronizingSelection;
    private readonly SubtitleStylePreviewScheduler preview;
    private readonly PreviewViewportControl sceneViewport;
    private readonly PreviewViewportControl textViewport;
    private readonly VideoFramePresenter sceneFrame;
    private readonly VideoFramePresenter textFrame;
    private SubtitleFontSelectionService? observedFonts;
    private long previewRevision;
    private Guid? previewPresetId;
    private bool disposed;
    internal Task PreviewCompletion => preview.Completion;

    /// <summary>First, isolate the parent context, then commit the semantic information of the compiled bindings and local controls.</summary>
    public StyleLibraryView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        this.FindControl<LibraryBrowser>("Browser")!.SearchChanged += SynchronizeSelection;
        sceneViewport = this.FindControl<PreviewViewportControl>("StylePreviewViewport")!;
        textViewport = this.FindControl<PreviewViewportControl>("StyleTextPreviewViewport")!;
        sceneFrame = this.FindControl<VideoFramePresenter>("StylePreviewFrame")!;
        textFrame = this.FindControl<VideoFramePresenter>("StyleTextPreviewFrame")!;
        preview = new(SubtitleStylePreviewRenderer.RenderPair, PresentPreview);
        DataContextChanged += (_, _) => ChangeModel();
        AttachedToVisualTree += (_, _) =>
        {
            RefreshPreview();
            _ = LoadFontCandidatesAsync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            CancelNumericDrags();
            preview.Invalidate(++previewRevision);
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty && !IsVisible)
            {
                CancelNumericDrags();
            }
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && e.Source is Control source &&
                source.GetSelfAndVisualAncestors().OfType<NumericDraftInput>().FirstOrDefault()?.Name is { } field &&
                model?.RestoreAppearanceField(field) == true)
            {
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        this.FindControl<ListBox>("StyleList")!.SelectionChanged += SelectionChanged;
        this.FindControl<FontFamilyPicker>("FontInput")!.FamilyCommitted +=
            (_, value) => model?.CommitFont(value.Selection);
        this.FindControl<FontFamilyPicker>("FontInput")!.PropertyChanged += OnFontPickerChanged;
        this.FindControl<SubtitleAlignmentPicker>("AlignmentPicker")!.AlignmentCommitted +=
            (_, value) => model?.CommitAlignment(value.Alignment);
        BindScalingSlider();
    }

    private void ChangeModel()
    {
        if (disposed)
        {
            return;
        }
        CancelNumericDrags();
        preview.Invalidate(++previewRevision);
        previewPresetId = null;
        if (observedFonts is not null)
        {
            observedFonts.Changed -= OnFontsChanged;
            observedFonts = null;
        }
        ResetPreview();
        if (model is not null)
        {
            model.PropertyChanged -= ModelChanged;
            model.DraftChanging -= OnDraftChanging;
            model.CommitPendingInputs = null;
            model.HasPendingInputs = null;
        }

        model = DataContext as StyleLibraryViewModel;
        if (model is not null)
        {
            model.PropertyChanged += ModelChanged;
            model.DraftChanging += OnDraftChanging;
            model.CommitPendingInputs = CommitFontInput;
            model.HasPendingInputs = () =>
            {
                var picker = this.FindControl<FontFamilyPicker>("FontInput")!;
                return picker.Text != picker.CurrentFont.DisplayName;
            };
            ObserveFonts();
            SynchronizeSelection();
            RefreshFontFamilies();
            LoadFont();
        }
        RefreshPreview();
    }

    private async void SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (synchronizingSelection || model is null)
        {
            return;
        }
        CancelNumericDrags();
        var list = this.FindControl<ListBox>("StyleList")!;
        var ids = list.Selection.SelectedItems.OfType<AegiNext.Core.Presets.SubtitleStylePreset>()
            .Select(value => value.Id).ToArray();
        var primary = e.AddedItems.OfType<AegiNext.Core.Presets.SubtitleStylePreset>().LastOrDefault()?.Id ??
            (model.SelectedStyle is { } current && ids.Contains(current.Id) ? current.Id : ids.Cast<Guid?>().FirstOrDefault());
        var currentModel = model;
        SynchronizeSelection();
        try
        {
            await currentModel.SelectStylesAsync(primary, ids);
        }
        finally
        {
            SynchronizeSelection();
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
                this.FindControl<ListBox>("StyleList")!, model.Styles, model.SelectedIds, model.SelectedStyle?.Id,
                item => item.Name);
        }
        finally
        {
            synchronizingSelection = false;
        }
    }

    private bool CommitFontInput()
    {
        var picker = this.FindControl<FontFamilyPicker>("FontInput")!;
        if (picker.CommitText())
        {
            return true;
        }
        model?.RejectFont();
        picker.Focus();
        return false;
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StyleLibraryViewModel.SelectedStyle) or nameof(StyleLibraryViewModel.SelectedIds))
        {
            CancelNumericDrags();
        }
        if (e.PropertyName == nameof(StyleLibraryViewModel.PreviewRevision))
        {
            RefreshPreview();
        }
        if (e.PropertyName is nameof(StyleLibraryViewModel.SelectedIds) or nameof(StyleLibraryViewModel.Styles))
        {
            SynchronizeSelection();
        }
        if (e.PropertyName is nameof(StyleLibraryViewModel.Styles) or nameof(StyleLibraryViewModel.Fonts))
        {
            ObserveFonts();
            RefreshFontFamilies();
            if (e.PropertyName == nameof(StyleLibraryViewModel.Fonts))
            {
                RefreshPreview();
            }
        }
        else if (e.PropertyName == nameof(StyleLibraryViewModel.DraftVersion))
        {
            LoadFont();
        }
        else if (e.PropertyName == nameof(StyleLibraryViewModel.AlignmentIndex))
        {
            this.FindControl<SubtitleAlignmentPicker>("AlignmentPicker")!.SetCurrentValue(
                SubtitleAlignmentPicker.AlignmentIndexProperty, model!.AlignmentIndex);
        }
    }

    private void OnDraftChanging(object? sender, EventArgs e) => CancelNumericDrags();

    private void CancelNumericDrags()
    {
        CancelScalingGesture();
        foreach (var title in this.GetVisualDescendants().OfType<NumericDragLabel>())
        {
            title.CancelDrag();
        }
    }

    private void RefreshFontFamilies()
    {
        var picker = this.FindControl<FontFamilyPicker>("FontInput")!;
        picker.PreviewProvider = model!.Fonts.PreviewProvider;
        picker.RefreshFontCandidates(model.Fonts.Candidates, model.Styles.Select(value => value.Style.FontFamily));
    }

    private void ObserveFonts()
    {
        if (ReferenceEquals(observedFonts, model?.Fonts))
        {
            return;
        }

        if (observedFonts is not null)
        {
            observedFonts.Changed -= OnFontsChanged;
        }

        observedFonts = model?.Fonts;
        if (observedFonts is not null)
        {
            observedFonts.Changed += OnFontsChanged;
        }
    }

    private void OnFontsChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnFontsChanged(sender, args));
            return;
        }

        if (!disposed && model is not null && ReferenceEquals(sender, observedFonts))
        {
            model.SetFonts(observedFonts!);
            RefreshFontFamilies();
            RefreshPreview();
        }
    }

    private void OnFontPickerChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == AutoCompleteBox.TextProperty)
        {
            model?.NotifyDraftChanged();
        }
        if (args.Property == AutoCompleteBox.IsDropDownOpenProperty &&
            this.FindControl<FontFamilyPicker>("FontInput")!.IsDropDownOpen)
        {
            _ = LoadFontCandidatesAsync();
        }
    }

    private async Task LoadFontCandidatesAsync()
    {
        var currentModel = model;
        var fonts = observedFonts;
        if (disposed || currentModel is null || fonts is null)
        {
            return;
        }

        try
        {
            await fonts.EnsureLoadedAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!disposed && ReferenceEquals(currentModel, model) && ReferenceEquals(fonts, observedFonts))
            {
                currentModel.SetPreviewError(error.Message);
            }
        }
    }

    private void LoadFont()
    {
        var preset = model!.Draft;
        var style = preset?.Style ?? new();
        this.FindControl<FontFamilyPicker>("FontInput")!.SetCurrentFont(
            new(style.FontFamily, style.FontVariant, !style.FontAssetId.HasValue));
    }

    private void ResetPreview()
    {
        sceneViewport.ResetView();
        textViewport.ResetView();
        sceneFrame.Clear();
        textFrame.Clear();
    }

    private void CancelPreviewInteraction()
    {
        sceneViewport.CancelInteraction();
        textViewport.CancelInteraction();
    }

    private void RefreshPreview()
    {
        var revision = ++previewRevision;
        preview.Invalidate(revision);
        if (disposed || model is null || !model.HasPreview)
        {
            previewPresetId = null;
            ResetPreview();
            model?.SetPreviewError(null);
            return;
        }
        if (previewPresetId != model.Draft!.Id)
        {
            previewPresetId = model.Draft.Id;
            ResetPreview();
            model.SetPreviewError(null);
        }
        if (!IsVisible || !this.IsAttachedToVisualTree() || !model.TryCreatePreviewPreset(out var preset))
        {
            return;
        }
        preview.Submit(new(revision, preset!, model.PreviewText,
            model.CanvasWidth, model.CanvasHeight, model.Fonts.Catalog ?? SystemFontCatalog.Empty));
    }

    private void PresentPreview(SubtitleStylePreviewResult result)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed || result.Request.Revision != previewRevision || model?.Draft?.Id != result.Request.Preset.Id ||
                !IsVisible || !this.IsAttachedToVisualTree())
            {
                return;
            }
            model.SetPreviewError(result.Error?.Message);
            if (result.Frame is { } frame && result.TextFrame is { } detail)
            {
                sceneFrame.Present(frame);
                textFrame.Present(detail);
            }
        });
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && preview is not null)
        {
            if (!IsVisible)
            {
                CancelPreviewInteraction();
            }
            RefreshPreview();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        CancelNumericDrags();
        ReleaseScalingBindings();
        disposed = true;
        previewRevision++;
        CancelPreviewInteraction();
        preview.Dispose();
        this.FindControl<FontFamilyPicker>("FontInput")!.PropertyChanged -= OnFontPickerChanged;
        if (observedFonts is not null)
        {
            observedFonts.Changed -= OnFontsChanged;
            observedFonts = null;
        }
        if (model is not null)
        {
            model.PropertyChanged -= ModelChanged;
            model.DraftChanging -= OnDraftChanging;
            model.CommitPendingInputs = null;
            model.HasPendingInputs = null;
        }
        sceneFrame.Dispose();
        textFrame.Dispose();
    }

    internal void SaveStyle()
    {
        if (model is null)
        {
            return;
        }

        var picker = this.FindControl<FontFamilyPicker>("FontInput")!;
        if (!picker.CommitText())
        {
            model.RejectFont();
            picker.Focus();
            return;
        }

        var command = model.SaveCommand;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        if (model.Error is not null && model.InvalidFieldKey is { } fieldKey)
        {
            var colorField = fieldKey.Split('.', 2);
            if (colorField.Length == 2 && this.FindControl<ColorDraftInput>(colorField[0]) is { } colorInput)
            {
                _ = colorInput.TryFocusInvalidField(colorField[1]);
                return;
            }
            if (!this.FindControl<VectorDraftInput>("ShadowOffsetInput")!.FocusField(fieldKey) &&
                !this.FindControl<SubtitleMarginsEditor>("MarginsEditor")!.FocusInvalidField(fieldKey) &&
                !this.FindControl<LayerPositionEditor>("PositionEditor")!.FocusInvalidField(fieldKey))
            {
                var input = this.FindControl<Control>(fieldKey) ?? this.FindControl<FontFamilyPicker>("FontInput")!;
                if (input is NumericDraftInput numeric)
                {
                    numeric.FocusInput();
                }
                else
                {
                    input.Focus();
                }
            }
        }
    }
}
