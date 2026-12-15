using Avalonia;
using Avalonia.Controls;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;

namespace AegiNext.Desktop.Layouts;

internal sealed class WorkbenchFloatingHostWindow : HostWindow
{
    private readonly Func<WorkbenchFloatingHostWindow, bool> closing;
    private readonly Action changed;

    internal WorkbenchFloatingHostWindow(WorkbenchDockFactory factory,
        Func<WorkbenchFloatingHostWindow, bool> closing, Action changed)
    {
        this.closing = closing;
        this.changed = changed;
        MinWidth = 260;
        MinHeight = 180;
        DockHost = new()
        {
            Factory = factory, InitializeFactory = false, InitializeLayout = false
        };
        WorkbenchDockTemplateCatalog.Install(DockHost);
        Content = DockHost;
        PositionChanged += (_, _) => changed();
        SizeChanged += (_, _) => changed();
    }

    protected override Type StyleKeyOverride => typeof(Window);

    internal DockControl DockHost { get; }
    internal bool IsApplyingLayout { get; set; }
    internal Size? NormalClientSize { get; set; }

    /// <summary>Project the root context provided by the Dock onto the spatial host.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataContextProperty && DockHost is not null)
        {
            DockHost.Layout = change.NewValue as IRootDock;
        }
    }

    /// <summary>When the floating window is closed, the panel inside is hidden first. Then, the window is detached from the host without releasing the workbench session.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!IsApplyingLayout && !closing(this))
        {
            e.Cancel = true;
            base.OnClosing(e);
            return;
        }
        IsTracked = false;
        DockHost.Layout = null;
        base.OnClosing(e);
    }

    /// <summary>After the native window is closed, the final space state is saved.</summary>
    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        changed();
    }
}
