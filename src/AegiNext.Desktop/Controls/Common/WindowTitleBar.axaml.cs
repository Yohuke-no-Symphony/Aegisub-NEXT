using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Controls.Common;

/// <summary>The title and menu provided by the compose host reserve space for platform measurement for the native window buttons.</summary>
public sealed partial class WindowTitleBar : UserControl
{
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<WindowTitleBar, string>(nameof(Title), string.Empty);
    public static readonly StyledProperty<Control?> MenuContentProperty =
        AvaloniaProperty.Register<WindowTitleBar, Control?>(nameof(MenuContent));
    public static readonly StyledProperty<Control?> CenterContentProperty =
        AvaloniaProperty.Register<WindowTitleBar, Control?>(nameof(CenterContent));
    public static readonly StyledProperty<Control?> RightContentProperty =
        AvaloniaProperty.Register<WindowTitleBar, Control?>(nameof(RightContent));
    public static readonly DirectProperty<WindowTitleBar, double> AvailableMenuWidthProperty =
        AvaloniaProperty.RegisterDirect<WindowTitleBar, double>(nameof(AvailableMenuWidth), control => control.AvailableMenuWidth);
    public static readonly StyledProperty<Thickness> CaptionInsetsProperty =
        AvaloniaProperty.Register<WindowTitleBar, Thickness>(nameof(CaptionInsets));

    private double availableMenuWidth;
    private readonly ContentControl centerPresenter;
    private readonly ContentControl rightPresenter;

    /// <summary>Create a universal title bar that does not hold any project, menu commands, or platform windows.</summary>
    public WindowTitleBar()
    {
        AvaloniaXamlLoader.Load(this);
        centerPresenter = this.FindControl<ContentControl>("CenterPresenter")!;
        rightPresenter = this.FindControl<ContentControl>("RightPresenter")!;
        var layout = this.FindControl<WindowTitleBarLayout>("ContentLayout")!;
        layout.AvailableMenuWidthChanged += (_, _) =>
            SetAndRaise(AvailableMenuWidthProperty, ref availableMenuWidth, layout.AvailableMenuWidth);
    }

    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public Control? MenuContent
    {
        get => GetValue(MenuContentProperty);
        set => SetValue(MenuContentProperty, value);
    }

    public Thickness CaptionInsets
    {
        get => GetValue(CaptionInsetsProperty);
        set => SetValue(CaptionInsetsProperty, value);
    }

    /// <summary>Centralized interactive content provided by the host.</summary>
    public Control? CenterContent
    {
        get => GetValue(CenterContentProperty);
        set => SetValue(CenterContentProperty, value);
    }

    /// <summary>The interactive content on the right side, provided by the host, is located before the area reserved for buttons in the native window.</summary>
    public Control? RightContent
    {
        get => GetValue(RightContentProperty);
        set => SetValue(RightContentProperty, value);
    }

    /// <summary>The available width of the menu, calculated based on the title bar and the actual dimensions of the interactive content.</summary>
    public double AvailableMenuWidth => availableMenuWidth;

    /// <summary>Use the customer area coordinates to distinguish between the title and menu that can be dragged, as well as the areas reserved for native buttons.</summary>
    public bool IsDragRegion(Point windowPoint)
    {
        if (TopLevel.GetTopLevel(this) is not Window window || !IsEffectivelyVisible ||
            window.TranslatePoint(windowPoint, this) is not { } point ||
            !new Rect(Bounds.Size).Contains(point) || point.X < CaptionInsets.Left ||
            point.X >= Bounds.Width - CaptionInsets.Right)
        {
            return false;
        }

        if (MenuContent is { IsEffectivelyVisible: true } menu &&
            this.TranslatePoint(point, menu) is { } menuPoint && new Rect(menu.Bounds.Size).Contains(menuPoint))
        {
            return false;
        }

        if (CenterContent is { IsEffectivelyVisible: true } &&
            this.TranslatePoint(point, centerPresenter) is { } centerPoint && new Rect(centerPresenter.Bounds.Size).Contains(centerPoint))
        {
            return false;
        }

        if (RightContent is { IsEffectivelyVisible: true } &&
            this.TranslatePoint(point, rightPresenter) is { } rightPoint && new Rect(rightPresenter.Bounds.Size).Contains(rightPoint))
        {
            return false;
        }

        return true;
    }
}
