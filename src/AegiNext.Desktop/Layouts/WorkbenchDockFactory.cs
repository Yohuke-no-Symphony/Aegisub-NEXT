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

    /// <summary>菜单中的浮动操作在浮窗内用于返回停靠，拖动仍走 SplitToWindow。</summary>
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

    /// <summary>拖动和菜单共用的浮动入口，必须在移除面板及折叠原容器之前记录位置。</summary>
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

    /// <summary>创建立即呈现的功能标签组，并允许最后一个面板隐藏。</summary>
    public override IToolDock CreateToolDock()
    {
        var result = new WorkbenchToolDock();
        result.CanCloseLastDockable = true;
        result.CanPin = false;
        return result;
    }

    /// <summary>创建立即呈现的工作区根，初始化 Dock 所需的固定区集合。</summary>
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

    /// <summary>创建按比例分割的空间容器，不复制其中的功能面板。</summary>
    public override IProportionalDock CreateProportionalDock()
    {
        return new WorkbenchProportionalDock();
    }

    /// <summary>面板脱离空间时取消手势，并安排捕获最新布局。</summary>
    public override void OnDockableUndocked(IDockable? dockable, DockOperation operation)
    {
        cancelGestures();
        base.OnDockableUndocked(dockable, operation);
        changed();
    }

    /// <summary>关闭或隐藏面板前取消正在进行的编辑手势。</summary>
    public override bool OnDockableClosing(IDockable? dockable)
    {
        if (dockable?.Id == WorkbenchPanelIds.SUBTITLE_DETAILS && !commitDrafts())
        {
            return false;
        }
        cancelGestures();
        return base.OnDockableClosing(dockable);
    }

    /// <summary>停靠完成后安排捕获最新空间拓扑。</summary>
    public override void OnDockableDocked(IDockable? dockable, DockOperation operation)
    {
        base.OnDockableDocked(dockable, operation);
        changed();
    }

    /// <summary>面板隐藏后安排保存显隐状态。</summary>
    public override void OnDockableHidden(IDockable? dockable)
    {
        base.OnDockableHidden(dockable);
        changed();
    }

    /// <summary>面板恢复后安排保存所在标签组及显隐状态。</summary>
    public override void OnDockableRestored(IDockable? dockable)
    {
        base.OnDockableRestored(dockable);
        changed();
    }

    /// <summary>面板移动后安排保存标签顺序及空间拓扑。</summary>
    public override void OnDockableMoved(IDockable? dockable)
    {
        base.OnDockableMoved(dockable);
        changed();
    }

    /// <summary>浮窗创建后安排保存窗口及面板布局。</summary>
    public override void OnWindowAdded(IDockWindow? window)
    {
        base.OnWindowAdded(window);
        changed();
    }

    /// <summary>浮窗移除后安排保存面板的恢复或隐藏结果。</summary>
    public override void OnWindowRemoved(IDockWindow? window)
    {
        base.OnWindowRemoved(window);
        changed();
    }
}
