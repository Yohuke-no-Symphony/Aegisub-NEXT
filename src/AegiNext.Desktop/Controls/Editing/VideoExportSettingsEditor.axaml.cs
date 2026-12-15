using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Editing;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls;

/// <summary>Edits the current video parameters in either the export panel or a preset draft.</summary>
public sealed partial class VideoExportSettingsEditor : UserControl
{
    private readonly ComboBox[] choices;
    private VideoExportSettingsViewModel? model;

    /// <summary>Keeps selector identities stable when the available codecs or localized labels change.</summary>
    public VideoExportSettingsEditor()
    {
        AvaloniaXamlLoader.Load(this);
        choices =
        [
            this.FindControl<ComboBox>("CodecCombo")!, this.FindControl<ComboBox>("ContainerCombo")!,
            this.FindControl<ComboBox>("SpeedCombo")!, this.FindControl<ComboBox>("AudioModeCombo")!,
            this.FindControl<ComboBox>("QualityModeCombo")!, this.FindControl<ComboBox>("BitrateModeCombo")!
        ];
        DataContextChanged += (_, _) => AttachModel(DataContext as VideoExportSettingsViewModel);
        AttachedToVisualTree += (_, _) => AttachModel(DataContext as VideoExportSettingsViewModel);
        DetachedFromVisualTree += (_, _) => AttachModel(null);
    }

    private void AttachModel(VideoExportSettingsViewModel? value)
    {
        if (ReferenceEquals(model, value))
        {
            return;
        }

        if (model is not null)
        {
            CancelNumericDrags();
            model.ChoicesRefreshing -= OnChoicesRefreshing;
            model.ChoicesRefreshed -= OnChoicesRefreshed;
        }
        model = value;
        if (model is not null)
        {
            model.ChoicesRefreshing += OnChoicesRefreshing;
            model.ChoicesRefreshed += OnChoicesRefreshed;
        }
    }

    internal void CancelNumericDrags()
    {
        foreach (var label in this.GetVisualDescendants().OfType<NumericDragLabel>())
        {
            label.CancelDrag();
        }
    }

    internal void FocusInvalidField(string fieldKey)
    {
        if (this.FindControl<Control>(fieldKey) is not { } field)
        {
            return;
        }
        if (field.GetLogicalAncestors().OfType<PropertySection>().FirstOrDefault() is { IsExpanded: false } section)
        {
            section.IsExpanded = true;
            UpdateLayout();
        }
        if (field is NumericDraftInput input)
        {
            input.FocusInput();
        }
        else
        {
            field.BringIntoView();
            field.Focus();
        }
    }

    private void OnChoicesRefreshing(object? sender, EventArgs e)
    {
        foreach (var choice in choices)
        {
            var selectedIndex = choice.SelectedIndex;
            choice.BeginInit();
            choice.SetCurrentValue(SelectingItemsControl.SelectedIndexProperty, selectedIndex);
        }
    }

    private void OnChoicesRefreshed(object? sender, EventArgs e)
    {
        var current = (VideoExportSettingsViewModel)sender!;
        var selection = new[] { current.Codec, current.Container, current.Speed, current.AudioMode, current.QualityMode, current.BitrateMode };
        for (var index = 0; index < choices.Length; index++)
        {
            choices[index].EndInit();
            choices[index].SetCurrentValue(SelectingItemsControl.SelectedIndexProperty, selection[index]);
        }
    }
}
