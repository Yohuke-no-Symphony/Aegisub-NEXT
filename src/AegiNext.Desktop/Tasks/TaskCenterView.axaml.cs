using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Tasks;

/// <summary>The standard task pop-up layer appears on the right side of the main window's title bar. This layer does not have access to shared task services.</summary>
public sealed partial class TaskCenterView : UserControl
{
    private readonly Flyout flyout;
    private readonly Border flyoutContent;
    private TopLevel? owner;

    /// <summary>The limit is such that the name can occupy up to half of the text area. Short names are arranged according to their width.</summary>
    public static FuncValueConverter<double, double> NameWidthConverter { get; } = new(width => Math.Max(0, width / 2));

    /// <summary>Load the local view, isolating the host's business data context.</summary>
    public TaskCenterView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        flyout = (Flyout)this.FindControl<Button>("TasksButton")!.Flyout!;
        flyoutContent = (Border)flyout.Content!;
        flyoutContent.AttachedToVisualTree += (_, _) => UpdateFlyoutWidth();
    }

    /// <summary>Close the pop-up layer that belongs to the current main window.</summary>
    public void CloseFlyout() => flyout.Hide();

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        owner = TopLevel.GetTopLevel(this);
        if (owner is not null)
        {
            owner.PropertyChanged += OnOwnerSizeChanged;
            UpdateFlyoutWidth();
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (owner is not null)
        {
            owner.PropertyChanged -= OnOwnerSizeChanged;
            owner = null;
        }

        CloseFlyout();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnOwnerSizeChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == TopLevel.ClientSizeProperty)
        {
            UpdateFlyoutWidth();
        }
    }

    private void UpdateFlyoutWidth()
    {
        if (owner is null || owner.ClientSize.Width <= 0)
        {
            return;
        }

        var screenWidth = owner.Screens?.ScreenFromTopLevel(owner)?.WorkingArea.Width / owner.RenderScaling;
        var inset = (Thickness)this.FindResource("WorkbenchInset")!;
        var maximumWidth = Math.Max(0, Math.Min(owner.ClientSize.Width, screenWidth ?? owner.ClientSize.Width) - inset.Left - inset.Right);
        flyoutContent.MaxWidth = maximumWidth;
        var presenter = flyoutContent.GetVisualAncestors().OfType<FlyoutPresenter>().FirstOrDefault();
        if (presenter is not null)
        {
            presenter.MaxWidth = maximumWidth;
        }
    }
}
