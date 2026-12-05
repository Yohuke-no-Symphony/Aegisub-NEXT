using AegiNext.Rendering.Fonts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls;

internal sealed class SubtitleStylePresetPicker : ComboBox
{
    private const double PREFERRED_POPUP_WIDTH = 416;
    internal static readonly AttachedProperty<SystemFontCatalog?> FontCatalogProperty =
        AvaloniaProperty.RegisterAttached<SubtitleStylePresetPicker, Visual, SystemFontCatalog?>(nameof(FontCatalog), inherits: true);

    private Popup? popup;

    internal SystemFontCatalog? FontCatalog
    {
        get => GetValue(FontCatalogProperty);
        set => SetValue(FontCatalogProperty, value);
    }

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ComboBox);

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        popup = e.NameScope.Get<Popup>("PART_Popup");
        popup.Placement = PlacementMode.BottomEdgeAlignedLeft;
        popup.VerticalOffset = 4;
        UpdatePopupWidth();
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        if (change.Property == BoundsProperty || change.Property == IsDropDownOpenProperty && IsDropDownOpen)
        {
            UpdatePopupWidth();
        }

        base.OnPropertyChanged(change);
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SetCurrentValue(IsDropDownOpenProperty, false);
        base.OnDetachedFromVisualTree(e);
    }

    private void UpdatePopupWidth()
    {
        if (popup is not null && TopLevel.GetTopLevel(this) is { } host)
        {
            popup.Width = Math.Max(Bounds.Width, Math.Min(PREFERRED_POPUP_WIDTH, host.ClientSize.Width));
        }
    }
}
