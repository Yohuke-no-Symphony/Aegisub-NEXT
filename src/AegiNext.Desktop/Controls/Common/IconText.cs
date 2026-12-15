using AegiNext.Desktop.Styling;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>The icons and text for the compose button are independent of the localization key.</summary>
public sealed class IconText : UserControl
{
    public static readonly StyledProperty<bool> ShowTextProperty = AvaloniaProperty.Register<IconText, bool>(nameof(ShowText), true);
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<IconText, string>(nameof(Text), string.Empty);
    public static readonly StyledProperty<string> IconKeyProperty = AvaloniaProperty.Register<IconText, string>(nameof(IconKey), "Settings");
    private readonly TextBlock label;
    private readonly StackPanel contentPanel;
    private readonly MaterialIcon icon = WorkbenchIcon.Create("Settings");

    /// <summary>Adopt the same shared font, line height, and icon layout as the host; do not change the DataContext setting of the host.</summary>
    public IconText()
    {
        this.Bind(AutomationProperties.NameProperty, this.GetObservable(TextProperty));
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        label = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        label.Bind(TextBlock.TextProperty, this.GetObservable(TextProperty));
        label.Bind(TextBlock.FontFamilyProperty, new DynamicResourceExtension("WorkbenchBodyFontFamily"));
        label.Bind(TextBlock.LineHeightProperty, new DynamicResourceExtension("WorkbenchInputLineHeight"));
        contentPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { icon, label }
        };
        Content = contentPanel;
        UpdateLabelVisibility();
    }

    public bool ShowText
    {
        get => GetValue(ShowTextProperty);
        set => SetValue(ShowTextProperty, value);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string IconKey
    {
        get => GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if ((change.Property == TextProperty || change.Property == ShowTextProperty) && contentPanel is not null)
        {
            UpdateLabelVisibility();
        }
        if (change.Property == IconKeyProperty)
        {
            icon.Kind = WorkbenchIcon.ResolveKind(IconKey);
        }
    }
    private void UpdateLabelVisibility()
    {
        label.IsVisible = ShowText && !string.IsNullOrEmpty(Text);
        contentPanel.Spacing = label.IsVisible ? 8 : 0;
    }

}
