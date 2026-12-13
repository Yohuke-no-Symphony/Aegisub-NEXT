using Dock.Model.Controls;
using Dock.Model.Core;

namespace AegiNext.Desktop.Layouts;

/// <summary>面板浮动前的容器位置、一个相邻面板和窗口边缘，按此顺序用于返回停靠。</summary>
internal sealed record WorkbenchDockReturnPosition(
    IToolDock Container,
    int TabIndex,
    IDock? ParentContainer,
    int ContainerIndex,
    Orientation? ParentOrientation,
    double ContainerShare,
    string? SiblingPanelId,
    bool BeforeSibling,
    DockOperation SiblingOperation,
    DockOperation WindowEdge);
