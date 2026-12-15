using System.ComponentModel;
using AegiNext.Desktop.Controls;
using AegiNext.Export.Presets;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.EffectLibrary.ExportPresets;

/// <summary>Rendering video export, preset selection, option refreshing, and error field adaptation.</summary>
public sealed partial class ExportSettingsView : UserControl
{
    private readonly ListBox presetList;
    private readonly VideoExportSettingsEditor videoEditor;
    private ExportSettingsViewModel? model;
    private bool synchronizingSelection;

    /// <summary>Isolate the parent context, load parameters for editing and batch processing, and establish connections between semantic elements.</summary>
    public ExportSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        this.FindControl<LibraryBrowser>("Browser")!.SearchChanged += SynchronizeSelection;
        presetList = this.FindControl<ListBox>("ExportPresetList")!;
        videoEditor = this.FindControl<VideoExportSettingsEditor>("VideoSettingsEditor")!;
        DataContextChanged += (_, _) => ChangeModel();
        DetachedFromVisualTree += (_, _) => videoEditor.CancelNumericDrags();
        PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty && !IsVisible)
            {
                videoEditor.CancelNumericDrags();
            }
        };
        presetList.SelectionChanged += OnSelectionChanged;
    }

    /// <summary>Focus on the field where the error occurs; only controls on this page will be considered.</summary>
    public void FocusInvalidField()
    {
        if (model is { Error: not null, InvalidFieldKey: { } fieldKey })
        {
            if (this.FindControl<Control>(fieldKey) is { } field)
            {
                field.Focus();
            }
            else
            {
                videoEditor.FocusInvalidField(fieldKey);
            }
        }
    }

    private void ChangeModel()
    {
        videoEditor.CancelNumericDrags();
        if (model is not null)
        {
            model.PropertyChanged -= OnModelChanged;
            model.DraftChanging -= OnDraftChanging;
        }
        model = DataContext as ExportSettingsViewModel;
        if (model is not null)
        {
            model.PropertyChanged += OnModelChanged;
            model.DraftChanging += OnDraftChanging;
            SynchronizeSelection();
        }
    }

    private async void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (synchronizingSelection || model is null)
        {
            return;
        }
        videoEditor.CancelNumericDrags();
        var ids = presetList.Selection.SelectedItems.OfType<VideoExportPreset>().Select(value => value.Id).ToArray();
        var primary = e.AddedItems.OfType<VideoExportPreset>().LastOrDefault()?.Id ??
            (model.SelectedPreset is { } current && ids.Contains(current.Id) ? current.Id : ids.Cast<Guid?>().FirstOrDefault());
        var selectedModel = model;
        SynchronizeSelection();
        try
        {
            await selectedModel.SelectPresetsAsync(primary, ids);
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
                this.FindControl<ListBox>("ExportPresetList")!, model.ExportPresets, model.SelectedIds, model.SelectedPreset?.Id,
                item => item.Name);
        }
        finally
        {
            synchronizingSelection = false;
        }
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExportSettingsViewModel.SelectedPreset) or nameof(ExportSettingsViewModel.SelectedIds))
        {
            videoEditor.CancelNumericDrags();
        }
        if (e.PropertyName is nameof(ExportSettingsViewModel.ExportPresets) or nameof(ExportSettingsViewModel.SelectedIds))
        {
            SynchronizeSelection();
        }
        else if (e.PropertyName == nameof(ExportSettingsViewModel.Error))
        {
            FocusInvalidField();
        }
    }

    private void OnDraftChanging(object? sender, EventArgs e) => videoEditor.CancelNumericDrags();
}
