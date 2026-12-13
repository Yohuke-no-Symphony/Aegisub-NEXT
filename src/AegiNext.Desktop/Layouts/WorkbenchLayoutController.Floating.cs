using Avalonia;
using Dock.Model.Controls;
using Dock.Model.Core;

namespace AegiNext.Desktop.Layouts;

internal sealed partial class WorkbenchLayoutController
{
    private void CaptureReturnPosition(IDockable dockable)
    {
        var moving = WorkbenchDockSnapshotCodec.Enumerate(dockable).OfType<WorkbenchDockPanel>().ToHashSet();
        var main = WorkbenchDockSnapshotCodec.Enumerate(root).ToHashSet();
        foreach (var panel in moving)
        {
            // Dock copies container IDs into floating windows; only the original object in the main tree is valid.
            if (!main.Contains(panel) || panel.Owner is not IToolDock container)
            {
                continue;
            }
            var parent = container.Owner as IDock;
            var siblings = ContentChildren(container);
            var index = Array.IndexOf(siblings, panel);
            var neighbor = siblings.Take(index).Reverse().Concat(siblings.Skip(index + 1))
                .OfType<WorkbenchDockPanel>().FirstOrDefault(candidate => !moving.Contains(candidate));
            var operation = DockOperation.Fill;
            IDockable branch = container;
            for (var ancestor = parent; neighbor is null && ancestor is not null; ancestor = ancestor.Owner as IDock)
            {
                var branches = ContentChildren(ancestor);
                var branchIndex = Array.IndexOf(branches, branch);
                if (ancestor is IProportionalDock split && branchIndex >= 0)
                {
                    // Prefer the nearest preceding branch, otherwise the following branch. Keep one panel only.
                    var adjacent = branches.Take(branchIndex).Reverse().Concat(branches.Skip(branchIndex + 1))
                        .FirstOrDefault(candidate => WorkbenchDockSnapshotCodec.Enumerate(candidate)
                            .OfType<WorkbenchDockPanel>().Any(value => !moving.Contains(value)));
                    if (adjacent is not null)
                    {
                        neighbor = WorkbenchDockSnapshotCodec.Enumerate(adjacent).OfType<WorkbenchDockPanel>()
                            .First(value => !moving.Contains(value));
                        var before = branchIndex < Array.IndexOf(branches, adjacent);
                        operation = split.Orientation == Orientation.Horizontal
                            ? before ? DockOperation.Left : DockOperation.Right
                            : before ? DockOperation.Top : DockOperation.Bottom;
                    }
                }
                branch = ancestor;
            }
            panel.ReturnPosition = new(container, index, parent,
                parent is null ? 0 : Array.IndexOf(ContentChildren(parent), container),
                (parent as IProportionalDock)?.Orientation, ShareInParent(container),
                neighbor?.Id, neighbor is not null && Array.IndexOf(siblings, neighbor) > index,
                operation, NearestWindowEdge(container));
        }
    }

    private bool RestoreFloating(IDockable dockable)
    {
        var moving = WorkbenchDockSnapshotCodec.Enumerate(dockable).OfType<WorkbenchDockPanel>().ToArray();
        var floating = moving.Where(panel => (root.Windows ?? []).Any(window => window.Layout is { } layout
            && WorkbenchDockSnapshotCodec.Enumerate(layout).Contains(panel))).ToArray();
        if (floating.Length == 0)
        {
            return false;
        }
        cancelGestures();
        foreach (var panel in floating.OrderBy(panel => panel.ReturnPosition?.TabIndex ?? 0))
        {
            var position = panel.ReturnPosition;
            factory.RemoveDockable(panel, true);
            panel.OriginalOwner = null;
            if (position is null || !RestoreToContainer(panel, position) && !RestoreBesideSibling(panel, position))
            {
                RestoreAtWindowEdge(panel, position?.WindowEdge ?? DockOperation.Right,
                    position?.ContainerShare ?? 0.25);
            }
            factory.SetActiveDockable(panel);
            if (panel.Owner is IDock target)
            {
                factory.SetFocusedDockable(target, panel);
            }
        }
        // Close only empty floating hosts; other tabs retain their views, drafts and return positions.
        foreach (var host in floatingHosts.ToArray())
        {
            if (host.Window?.Layout is { } layout
                && !WorkbenchDockSnapshotCodec.Enumerate(layout).OfType<WorkbenchDockPanel>().Any())
            {
                host.Close();
            }
        }
        ScheduleCapture();
        return true;
    }

    private bool RestoreToContainer(WorkbenchDockPanel panel, WorkbenchDockReturnPosition position)
    {
        var main = WorkbenchDockSnapshotCodec.Enumerate(root).ToHashSet();
        if (main.Contains(position.Container))
        {
            InsertTab(position.Container, panel, position.TabIndex);
            return true;
        }
        // A single-panel container may have collapsed. Rebuild its slot if the parent split still exists.
        if (position.ParentContainer is not { } parent || !main.Contains(parent)
            || parent is IProportionalDock split && split.Orientation != position.ParentOrientation
            || parent is not IProportionalDock && ContentChildren(parent).Length != 0)
        {
            return false;
        }
        var tabs = NewReturnContainer(position);
        InsertSplitChild(parent, tabs, position.ContainerIndex, position.ContainerShare);
        InsertTab(tabs, panel, position.TabIndex);
        return true;
    }

    private bool RestoreBesideSibling(WorkbenchDockPanel panel, WorkbenchDockReturnPosition position)
    {
        var sibling = WorkbenchDockSnapshotCodec.Enumerate(root).OfType<WorkbenchDockPanel>()
            .FirstOrDefault(value => value.Id == position.SiblingPanelId);
        if (sibling?.Owner is not IToolDock target)
        {
            return false;
        }
        if (position.SiblingOperation == DockOperation.Fill)
        {
            var siblingIndex = target.VisibleDockables!.IndexOf(sibling);
            // The saved tab index tells which side of the one remembered sibling the panel occupied.
            InsertTab(target, panel, siblingIndex + (position.BeforeSibling ? 0 : 1));
        }
        else
        {
            var tabs = NewReturnContainer(position);
            SplitBeside(target, tabs, position.SiblingOperation, position.ContainerShare);
            InsertTab(tabs, panel, 0);
        }
        return true;
    }

    private void RestoreAtWindowEdge(WorkbenchDockPanel panel, DockOperation edge, double share)
    {
        var tabs = factory.CreateToolDock();
        tabs.Id = "workspace-returned-" + Guid.NewGuid().ToString("N");
        tabs.VisibleDockables = factory.CreateList<IDockable>();
        if (ContentChildren(root).OfType<IDock>().FirstOrDefault() is { } content)
        {
            SplitBeside(content, tabs, edge, share);
        }
        else
        {
            factory.AddDockable(root, tabs);
        }
        factory.AddDockable(tabs, panel);
    }

    private IToolDock NewReturnContainer(WorkbenchDockReturnPosition position)
    {
        var tabs = factory.CreateToolDock();
        tabs.Id = "workspace-returned-" + Guid.NewGuid().ToString("N");
        tabs.VisibleDockables = factory.CreateList<IDockable>();
        // Other panels from this same tab group should reuse the reconstructed container.
        foreach (var panel in panels.Values)
        {
            if (panel.ReturnPosition is { } saved && ReferenceEquals(saved.Container, position.Container))
            {
                panel.ReturnPosition = saved with { Container = tabs };
            }
        }
        return tabs;
    }

    private void InsertTab(IToolDock tabs, WorkbenchDockPanel panel, int index)
    {
        // Tabs from a floating group can return in any order, including later tabs before earlier ones.
        var following = tabs.VisibleDockables?.OfType<WorkbenchDockPanel>().FirstOrDefault(value =>
            value.ReturnPosition is { } saved && ReferenceEquals(saved.Container, tabs) && saved.TabIndex > index);
        if (following is not null)
        {
            index = Math.Min(index, tabs.VisibleDockables!.IndexOf(following));
        }
        factory.InsertDockable(tabs, panel, Math.Clamp(index, 0, tabs.VisibleDockables?.Count ?? 0));
    }

    private void InsertSplitChild(IDock parent, IToolDock tabs, int index, double share)
    {
        var children = ContentChildren(parent);
        index = Math.Clamp(index, 0, children.Length);
        var rawIndex = index < children.Length ? parent.VisibleDockables!.IndexOf(children[index])
            : parent.VisibleDockables?.Count ?? 0;
        var total = children.Sum(ValidProportion);
        share = Math.Clamp(share, 0.01, 0.99);
        foreach (var child in children)
        {
            child.Proportion = ValidProportion(child) / total * (1 - share);
        }
        tabs.Proportion = children.Length == 0 ? 1 : share;
        if (children.Length > 0)
        {
            var splitter = factory.CreateProportionalDockSplitter();
            splitter.CanResize = true;
            splitter.ResizePreview = true;
            factory.InsertDockable(parent, splitter, rawIndex++);
            if (index < children.Length)
            {
                rawIndex--;
            }
        }
        factory.InsertDockable(parent, tabs, rawIndex);
    }

    private void SplitBeside(IDock target, IToolDock tabs, DockOperation operation, double share)
    {
        factory.SplitToDock(target, tabs, operation);
        if (tabs.Owner is IProportionalDock parent)
        {
            var children = ContentChildren(parent);
            var others = children.Where(child => !ReferenceEquals(child, tabs)).ToArray();
            var total = others.Sum(ValidProportion);
            share = Math.Clamp(share, 0.01, 0.99);
            tabs.Proportion = share;
            foreach (var child in others)
            {
                child.Proportion = ValidProportion(child) / total * (1 - share);
            }
        }
    }

    private DockOperation NearestWindowEdge(IDockable dockable)
    {
        var bounds = new Rect(0, 0, Math.Max(1, dockHost.Bounds.Width), Math.Max(1, dockHost.Bounds.Height));
        var area = bounds;
        var path = new Stack<IDockable>();
        for (var current = dockable; !ReferenceEquals(current, root) && current.Owner is not null; current = current.Owner)
        {
            path.Push(current);
        }
        foreach (var child in path)
        {
            if (child.Owner is not IProportionalDock parent)
            {
                continue;
            }
            var siblings = ContentChildren(parent);
            var total = siblings.Sum(ValidProportion);
            var before = siblings.TakeWhile(value => !ReferenceEquals(value, child)).Sum(ValidProportion) / total;
            var share = ValidProportion(child) / total;
            area = parent.Orientation == Orientation.Horizontal
                ? new(area.X + area.Width * before, area.Y, area.Width * share, area.Height)
                : new(area.X, area.Y + area.Height * before, area.Width, area.Height * share);
        }
        return new[] { (DockOperation.Left, area.Center.X), (DockOperation.Top, area.Center.Y),
            (DockOperation.Right, bounds.Right - area.Center.X), (DockOperation.Bottom, bounds.Bottom - area.Center.Y) }
            .MinBy(value => value.Item2).Item1;
    }

    private static IDockable[] ContentChildren(IDock dock) => (dock.VisibleDockables ?? [])
        .Where(child => child is not ISplitter).ToArray();

    private static double ValidProportion(IDockable dockable) =>
        double.IsFinite(dockable.Proportion) && dockable.Proportion > 0 ? dockable.Proportion : 1;

    private static double ShareInParent(IDockable dockable) => dockable.Owner is IDock parent
        ? ValidProportion(dockable) / ContentChildren(parent).Sum(ValidProportion) : 1;
}
