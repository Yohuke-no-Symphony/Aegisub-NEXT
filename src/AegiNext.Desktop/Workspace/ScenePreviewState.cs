using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Settings;

namespace AegiNext.Desktop.Workspace;

/// <summary>A pure scene projection on the unique video editing surface, shared with the project snapshot. It does not contain any bitmaps or controllers.</summary>
internal sealed record ScenePreviewState(ProjectDocument Document, ProjectLayer? SelectedLayer, MediaTime Position,
    CanvasEditMode Mode, string AssetDirectory, bool IsEditingPose, bool IsInteractive = false,
    PreviewQuality Quality = PreviewQuality.LOW, ShapeKind CreationShapeKind = ShapeKind.RECTANGLE,
    AnimationTrackTarget SpatialTarget = default);
