using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;

namespace AegiNext.Desktop.Layouts;

internal sealed class WorkbenchDockFactory : Factory
{
    private readonly Action cancelGestures;
    private readonly Action changed;
    private readonly Func<bool> commitDrafts;

    internal Action<IDockable>? CaptureReturnPosition { get; set; }
    internal Func<IDockable, bool>? RestoreFloating { get; set; }

    /// <summary>The floating operations in the menu are used within the floating window to return to the docked state. Dragging still follows the SplitToWindow convention.</summary>
    public override void FloatDockable(IDockable dockable, DockWindowOptions? options)
    {
        if (RestoreFloating?.Invoke(dockable) != true)
        {
            base.FloatDockable(dockable, options);
        }
    }

    public override void FloatAllDockables(IDockable dockable, DockWindowOptions? options)
    {
        if (dockable.Owner is IDock dock)
        {
            if (RestoreFloating?.Invoke(dock) == true)
            {
                return;
            }
            CaptureReturnPosition?.Invoke(dock);
        }
        base.FloatAllDockables(dockable, options);
    }

    /// <summary>The floating entry shared by the drag and menu must be recorded in its position before removing the panel and folding the original container.</summary>
    public override void SplitToWindow(IDock dock, IDockable dockable, double x, double y,
        double width, double height, DockWindowOptions? options)
    {
        CaptureReturnPosition?.Invoke(dockable);
        base.SplitToWindow(dock, dockable, x, y, width, height, options);
    }

    internal WorkbenchDockFactory(Func<IHostWindow?> createHost, Action cancelGestures, Action changed, Func<bool>? commitDrafts = null)
    {
        this.cancelGestures = cancelGestures;
        this.changed = changed;
        this.commitDrafts = commitDrafts ?? (() => true);
        HostWindowLocator = new Dictionary<string, Func<IHostWindow?>> { [nameof(IDockWindow)] = createHost };
        HideToolsOnClose = true;
    }

    /// <summary>The created function tag group is displayed immediately, and it is possible to hide the last panel if desired.</summary>
    public override IToolDock CreateToolDock()
    {
        var result = new WorkbenchToolDock();
        result.CanCloseLastDockable = true;
        result.CanPin = false;
        return result;
    }

    /// <summary>The workspace root is created immediately, and the necessary fixed areas for initializing the Dock are initialized.</summary>
    public override IRootDock CreateRootDock()
    {
        return new WorkbenchRootDock
        {
            LeftPinnedDockables = CreateList<IDockable>(),
            RightPinnedDockables = CreateList<IDockable>(),
            TopPinnedDockables = CreateList<IDockable>(),
            BottomPinnedDockables = CreateList<IDockable>()
        };
    }

    /// <summary>Creating a space container with proportional division. The function panels within it are not copied.</summary>
    public override IProportionalDock CreateProportionalDock()
    {
        return new WorkbenchProportionalDock();
    }

    /// <summary>When the panel exits the space, the gesture is canceled, and efforts are made to capture the latest layout.</summary>
    public override void OnDockableUndocked(IDockable? dockable, DockOperation operation)
    {
        cancelGestures();
        base.OnDockableUndocked(dockable, operation);
        changed();
    }

    /// <summary>Cancel the ongoing editing gestures before closing or hiding the panel.</summary>
    public override bool OnDockableClosing(IDockable? dockable)
    {
        if (dockable?.Id == WorkbenchPanelIds.SUBTITLE_DETAILS && !commitDrafts())
        {
            return false;
        }
        cancelGestures();
        return base.OnDockableClosing(dockable);
    }

    /// <summary>After the docking is completed, it is necessary to capture the latest spatial topology.</summary>
    public override void OnDockableDocked(IDockable? dockable, DockOperation operation)
    {
        base.OnDockableDocked(dockable, operation);
        changed();
    }

    /// <summary>After the panel is hidden, arrange the saving of its display status.</summary>
    public override void OnDockableHidden(IDockable? dockable)
    {
        base.OnDockableHidden(dockable);
        changed();
    }

    /// <summary>After the panel is restored, determine the tag group to which it should be saved, as well as its visibility status.</summary>
    public override void OnDockableRestored(IDockable? dockable)
    {
        base.OnDockableRestored(dockable);
        changed();
    }

    /// <summary>After the panel is moved, it's necessary to arrange the tags in the correct order and determine the spatial topology.</summary>
    public override void OnDockableMoved(IDockable? dockable)
    {
        base.OnDockableMoved(dockable);
        changed();
    }

    /// <summary>After creating the floating window, arrange the layout of the window and panels.</summary>
    public override void OnWindowAdded(IDockWindow? window)
    {
        base.OnWindowAdded(window);
        changed();
    }

    /// <summary>After the floating window is removed, it is necessary to arrange for the restoration of the panel or to hide its contents.</summary>
    public override void OnWindowRemoved(IDockWindow? window)
    {
        base.OnWindowRemoved(window);
        changed();
    }
}
