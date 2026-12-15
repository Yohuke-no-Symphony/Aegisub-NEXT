using Dock.Model.Controls;
using Dock.Model.Core;

namespace AegiNext.Desktop.Layouts;

/// <summary>The position of the container before the panel floats, a neighboring panel, and the edge of the window are used in this order to return to its original position.</summary>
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
