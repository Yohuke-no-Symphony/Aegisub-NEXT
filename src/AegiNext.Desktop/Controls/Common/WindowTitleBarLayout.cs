using Avalonia;
using Avalonia.Controls;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>Assign menus and titles according to the actual width of the interactive content. Keep enough space for entries in the center and on the right side.</summary>
public sealed class WindowTitleBarLayout : Panel
{
    private const double CONTENT_SPACING = 12;
    private double availableMenuWidth;

    public static readonly StyledProperty<Thickness> CaptionInsetsProperty =
        WindowTitleBar.CaptionInsetsProperty.AddOwner<WindowTitleBarLayout>();

    static WindowTitleBarLayout()
    {
        AffectsMeasure<WindowTitleBarLayout>(CaptionInsetsProperty);
    }

    public Thickness CaptionInsets
    {
        get => GetValue(CaptionInsetsProperty);
        set => SetValue(CaptionInsetsProperty, value);
    }

    public event EventHandler? AvailableMenuWidthChanged;
    public double AvailableMenuWidth => availableMenuWidth;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 4)
        {
            return base.MeasureOverride(availableSize);
        }

        var menu = Children[0];
        var center = Children[1];
        var title = Children[2];
        var right = Children[3];
        right.Measure(availableSize);
        var rightWidth = right is ContentControl { Content: TitleBarActions { IsVisible: true } actions }
            ? actions.MeasureWidestGroup(availableSize)
            : right.DesiredSize.Width;
        var rightSpacing = rightWidth > 0 ? CONTENT_SPACING : 0;
        var contentWidth = Math.Max(0, availableSize.Width - rightWidth - rightSpacing);
        if (center is ContentControl { Content: TitleBarNavigation navigation } && menu is ContentControl { Content: null })
        {
            SetAvailableMenuWidth(0);
            menu.Measure(default);
            title.Measure(new(contentWidth, availableSize.Height));
            var start = title.DesiredSize.Width + CONTENT_SPACING * 2;
            var midpoint = WindowMidpoint(availableSize.Width);
            var room = Math.Min(midpoint - start, contentWidth - midpoint);
            navigation.Fit(center, Math.Max(0, room * 2), availableSize.Height);
            center.Measure(new(Math.Max(0, contentWidth - start), availableSize.Height));
            return new(start + center.DesiredSize.Width + rightSpacing + rightWidth,
                Math.Max(title.DesiredSize.Height, Math.Max(center.DesiredSize.Height, right.DesiredSize.Height)));
        }
        var hasCenter = center is ContentControl { Content: not null };
        if (hasCenter && !title.IsVisible)
        {
            title.Measure(default);
            var availableMenu = Math.Max(0, contentWidth - CONTENT_SPACING);
            SetAvailableMenuWidth(availableMenu);
            menu.Measure(new(availableMenu, availableSize.Height));
            var bounds = CenterBounds(availableSize, menu.DesiredSize.Width, contentWidth);
            center.Measure(bounds.Size);
            return new(menu.DesiredSize.Width + CONTENT_SPACING + center.DesiredSize.Width + rightSpacing + rightWidth,
                Math.Max(menu.DesiredSize.Height, Math.Max(center.DesiredSize.Height, right.DesiredSize.Height)));
        }
        center.Measure(new(contentWidth, availableSize.Height));
        title.Measure(new(double.PositiveInfinity, availableSize.Height));
        var menuWidth = hasCenter
            ? Math.Max(0, (contentWidth - center.DesiredSize.Width) / 2 - CONTENT_SPACING)
            : Math.Max(0, contentWidth - Math.Min(title.DesiredSize.Width, contentWidth / 2) - CONTENT_SPACING);
        SetAvailableMenuWidth(menuWidth);
        menu.Measure(new(menuWidth, availableSize.Height));
        var titleWidth = hasCenter ? menuWidth : Math.Max(0, contentWidth - menu.DesiredSize.Width - CONTENT_SPACING);
        title.Measure(new(titleWidth, availableSize.Height));
        return new(menu.DesiredSize.Width + center.DesiredSize.Width + title.DesiredSize.Width + rightWidth +
            rightSpacing + CONTENT_SPACING * (hasCenter ? 2 : 1),
            Math.Max(right.DesiredSize.Height, Math.Max(center.DesiredSize.Height, Math.Max(menu.DesiredSize.Height, title.DesiredSize.Height))));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 4)
        {
            return base.ArrangeOverride(finalSize);
        }

        var menu = Children[0];
        var center = Children[1];
        var title = Children[2];
        var right = Children[3];
        var rightWidth = Math.Min(right.DesiredSize.Width, finalSize.Width);
        var rightSpacing = rightWidth > 0 ? CONTENT_SPACING : 0;
        var contentWidth = Math.Max(0, finalSize.Width - rightWidth - rightSpacing);
        right.Arrange(new(finalSize.Width - rightWidth, 0, rightWidth, finalSize.Height));
        var hasCenter = center is ContentControl { Content: not null };
        if (center is ContentControl { Content: TitleBarNavigation navigation } && menu is ContentControl { Content: null })
        {
            menu.Arrange(default);
            title.Arrange(new(CONTENT_SPACING, 0, title.DesiredSize.Width, finalSize.Height));
            var start = title.DesiredSize.Width + CONTENT_SPACING * 2;
            var width = Math.Min(center.DesiredSize.Width, Math.Max(0, contentWidth - start));
            var left = navigation.IsCompact ? start : WindowMidpoint(finalSize.Width) - width / 2;
            center.Arrange(new(left, 0, width, finalSize.Height));
        }
        else if (hasCenter && !title.IsVisible)
        {
            title.Arrange(default);
            var availableMenu = Math.Max(0, contentWidth - CONTENT_SPACING);
            SetAvailableMenuWidth(availableMenu);
            var width = Math.Min(menu.DesiredSize.Width, availableMenu);
            menu.Arrange(new(0, 0, width, finalSize.Height));
            var bounds = CenterBounds(finalSize, width, contentWidth);
            var desired = Math.Min(bounds.Width, center.DesiredSize.Width);
            center.Arrange(new(bounds.Center.X - desired / 2, 0, desired, finalSize.Height));
        }
        else if (hasCenter)
        {
            var centerWidth = Math.Min(center.DesiredSize.Width, contentWidth);
            var centerLeft = (contentWidth - centerWidth) / 2;
            var sideWidth = Math.Max(0, centerLeft - CONTENT_SPACING);
            SetAvailableMenuWidth(sideWidth);
            menu.Arrange(new(0, 0, Math.Min(menu.DesiredSize.Width, sideWidth), finalSize.Height));
            center.Arrange(new(centerLeft, 0, centerWidth, finalSize.Height));
            title.Arrange(new(centerLeft + centerWidth + CONTENT_SPACING, 0, sideWidth, finalSize.Height));
        }
        else
        {
            var menuWidth = Math.Min(menu.DesiredSize.Width, contentWidth);
            menu.Arrange(new(0, 0, menuWidth, finalSize.Height));
            center.Arrange(new(0, 0, 0, finalSize.Height));
            title.Arrange(new(menuWidth + CONTENT_SPACING, 0,
                Math.Max(0, contentWidth - menuWidth - CONTENT_SPACING), finalSize.Height));
        }

        return finalSize;
    }

    private Rect CenterBounds(Size size, double menuWidth, double right)
    {
        var start = Math.Min(right, menuWidth + CONTENT_SPACING);
        var midpoint = WindowMidpoint(size.Width);
        if (midpoint <= start || midpoint >= right)
        {
            return new(start, 0, right - start, size.Height);
        }
        var radius = Math.Min(midpoint - start, right - midpoint);
        return new(midpoint - radius, 0, radius * 2, size.Height);
    }

    private double WindowMidpoint(double width) => (width + CaptionInsets.Right - CaptionInsets.Left) / 2;

    private void SetAvailableMenuWidth(double value)
    {
        if (availableMenuWidth.Equals(value))
        {
            return;
        }

        availableMenuWidth = value;
        AvailableMenuWidthChanged?.Invoke(this, EventArgs.Empty);
    }
}
