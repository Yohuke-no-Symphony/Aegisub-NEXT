using AegiNext.Core.Projects;
using AegiNext.Core.Editing;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private MediaTime? inspectorTime;
    private Guid? inspectorLayerId;
    private bool? inspectorCanAddKeyframe;
    private ProjectDocument? canvasGestureSource;

    internal SceneEditingState SceneEditing { get; } = new();

    internal AnimationEditTarget? AnimationTarget => SelectedLayer is { } layer
        ? SceneEditing.GestureTarget ?? SceneEditing.DraftTarget ?? AnimationOptionsTarget ?? new(layer.Id, SelectedKeyTime ?? LayerAnimationTiming.ClampTime(layer, ProjectPosition - layer.Start + layer.AnimationOffset), SelectedKeyTime is not null, SceneEditing.Target)
        : null;

    internal MediaTime EditingPosition => SelectedLayer is { } layer && (SceneEditing.GestureTarget?.LocalTime ?? SelectedKeyTime) is { } time
        ? layer.Start + time - layer.AnimationOffset : ProjectPosition;

    internal event EventHandler? SceneGestureCancellationRequested;

    internal void CancelSceneGesture()
    {
        CancelCanvasGesture();
        MaskEditing.CancelGesture();
        SceneGestureCancellationRequested?.Invoke(this, EventArgs.Empty);
    }

    private void FreezeDraftTarget()
    {
        if (SceneEditing.DraftTarget is not null || SelectedLayer is not { } layer)
        {
            return;
        }
        var local = SelectedKeyTime ?? (inspectorTime ?? ProjectPosition) - layer.Start + layer.AnimationOffset;
        SceneEditing.DraftTarget = AnimationOptionsTarget ?? new(layer.Id, LayerAnimationTiming.ClampTime(layer, local), SelectedKeyTime is not null, SceneEditing.Target);
        _ = RunCommandAsync(PauseForSceneEditAsync);
    }

    internal Task PauseForSceneEditAsync() => controller.Snapshot.State == AegiNext.Media.Playback.VideoPlaybackState.PLAYING
        ? controller.PauseAsync() : Task.CompletedTask;

    internal bool BeginCanvasGesture()
    {
        if (!TryCommitDrafts() || AnimationTarget is not { } target)
        {
            return false;
        }
        canvasGestureSource = editor.Snapshot;
        SceneEditing.GestureTarget = target with { Target = new AnimationTrackTarget(AnimationProperty.POSITION) };
        _ = RunCommandAsync(PauseForSceneEditAsync);
        return true;
    }

    internal void CancelCanvasGesture()
    {
        canvasGestureSource = null;
        SceneEditing.GestureTarget = null;
    }

    internal Task CommitCanvasAsync(CanvasLayerEditEventArgs value) => RunCommandAsync(() => EditAsync(() =>
    {
        var layer = SelectedLayer;
        var target = SceneEditing.GestureTarget;
        var captured = canvasGestureSource;
        CancelCanvasGesture();
        if (layer is null || target is null || layer.Id != value.LayerId || !ReferenceEquals(captured, editor.Snapshot))
        {
            return;
        }
        var document = editor.Snapshot;
        var prepared = WorkspaceDraftOperations.UpdateLayer(document, layer.Id, item => item with
        {
            MotionPath = value.Path,
            Shape = item.Shape is not null && value.Shape is { } shape ? shape : item.Shape
        });
        var transform = layer.Transform;
        foreach (var (property, changed, original) in new[]
        {
            (AnimationProperty.POSITION, value.Transform.Position, transform.Position),
            (AnimationProperty.SCALE, value.Transform.Scale, transform.Scale)
        })
        {
            if (changed != original)
            {
                var evaluated = AnimationEditOperations.Value(layer, property, target, original);
                prepared = AnimationEditOperations.SetValue(prepared, target, property,
                    new ScenePoint(evaluated.X + changed.X - original.X, evaluated.Y + changed.Y - original.Y));
            }
        }
        if (value.Transform.Rotation != transform.Rotation)
        {
            var evaluated = AnimationEditOperations.Value(layer, AnimationProperty.ROTATION_3D, target,
                new SceneVector3(transform.RotationX, transform.RotationY, transform.Rotation));
            prepared = AnimationEditOperations.SetValue(prepared, target, AnimationProperty.ROTATION_3D,
                evaluated with { Z = evaluated.Z + value.Transform.Rotation - transform.Rotation });
        }
        if (value.Transform.ProjectionTranslation != transform.ProjectionTranslation)
        {
            prepared = WorkspaceDraftOperations.UpdateLayer(prepared, layer.Id, item => item with
            {
                Transform = item.Transform with { ProjectionTranslation = value.Transform.ProjectionTranslation }
            });
        }
        if (prepared != document)
        {
            editor.Apply("Edit scene in video preview", _ => prepared);
        }
    }));

    private void RefreshAnimatedInspectorAtTime()
    {
        var layer = SelectedLayer;
        if (layer is null || AnimationTarget is not { } target)
        {
            inspectorTime = null;
            inspectorLayerId = null;
            inspectorCanAddKeyframe = null;
            return;
        }
        var canAdd = CanAddEffectPropertyKeyframe(layer.Id);
        var boundaryChanged = inspectorCanAddKeyframe != canAdd || inspectorLayerId != layer.Id;
        var timeChanged = inspectorTime != target.LocalTime || inspectorLayerId != layer.Id;
        if (effectsDirty || stylesDirty || !timeChanged && !boundaryChanged)
        {
            return;
        }
        inspectorTime = target.LocalTime;
        inspectorLayerId = layer.Id;
        inspectorCanAddKeyframe = canAdd;
        using var update = BeginWorkbenchUpdate();
        var animated = !layer.Tracks.IsEmpty || !layer.Effects.IsEmpty || layer.MotionPath is not null;
        if (timeChanged && animated)
        {
            var placement = ResolvePlacement(editor.Snapshot, layer);
            RefreshAnimatedStyleValues(layer, placement);
            RefreshInspectorValues(layer, placement);
            layerEditing.RefreshPlaybackKeyframeValue(layer);
            if (layer.Mask is not null)
            {
                MaskEditing.RefreshAtTime(layer);
            }
        }
        if (boundaryChanged || timeChanged && animated)
        {
            ViewModel.Effects.RefreshPlaybackRows(layer, canAdd, boundaryChanged);
        }
    }

    internal void RefreshMaskPreview() => RefreshEditingPreview();

    private void RefreshEditingPreview(bool refreshDrawingTools = true)
    {
        var document = PreviewDocument;
        var layer = ReferenceEquals(document, DocumentSnapshot) ? SelectedLayer :
            SelectedLayerId is { } id ? document.Layers.FirstOrDefault(value => value.Id == id) : null;
        if (layer is not null && document.Tracks.Any(track => track.Id == layer.TrackId && track.IsHidden))
        {
            layer = null;
        }
        var editingPose = layer is not null && (SelectedKeyTime is not null || SceneEditing.GestureTarget is not null);
        ViewModel.Preview.Scene = new(document, layer, editingPose ? EditingPosition : ProjectPosition, SceneEditing.Mode,
            ProjectDirectory, editingPose, playback.UsesInteractiveQuality,
            preferences.PreviewQuality, SceneEditing.CreationShapeKind, SceneEditing.Target);
        if (refreshDrawingTools)
        {
            ViewModel.DrawingTools.RefreshState();
        }
        Volatile.Write(ref previewState, CreatePreviewState(document));
    }

    private double InspectorValue(ProjectLayer layer, AnimationProperty property, double fallback)
    {
        var identity = SceneEditing.Target with { Property = property, NodeId = null,
            State = AnimationPropertyMetadata.IsSubtitleVisualProperty(property) ? SceneEditing.Target.State : SubtitleAnimationState.NORMAL };
        if ((identity.TextRangeId is not null && Panels.Effects.EffectsPanelViewModel.IsRangeProperty(property) ||
             identity.State != SubtitleAnimationState.NORMAL && Panels.Effects.EffectsPanelViewModel.IsAppearanceProperty(property)) &&
            layer.SubtitleId is { } id)
        {
            fallback = SubtitleAnimationEvaluation.GetBaseValue(layer, GetSubtitle(DocumentSnapshot, id), identity).Scalar;
        }
        return AnimationTarget is { } target ? AnimationEditOperations.Value(layer, property, target, fallback) : fallback;
    }

    private ScenePoint InspectorVector(ProjectLayer layer, AnimationProperty property, ScenePoint fallback)
    {
        var identity = SceneEditing.Target with { Property = property, NodeId = null,
            State = AnimationPropertyMetadata.IsSubtitleVisualProperty(property) ? SceneEditing.Target.State : SubtitleAnimationState.NORMAL };
        if (identity.TextRangeId is not null && Panels.Effects.EffectsPanelViewModel.IsRangeProperty(property) && layer.SubtitleId is { } id)
        {
            fallback = SubtitleAnimationEvaluation.GetBaseValue(layer, GetSubtitle(DocumentSnapshot, id), identity).Vector;
        }
        return AnimationTarget is { } target ? AnimationEditOperations.Value(layer, property, target, fallback) : fallback;
    }

    private SceneColor InspectorColor(ProjectLayer layer, SceneColor color, bool stroke) =>
        AnimationTarget is { } target
            ? AnimationEditOperations.Value(layer, stroke ? AnimationProperty.STROKE : AnimationProperty.FILL, target, color)
            : color;

    private SceneColor PrepareColor(ref ProjectDocument document, ProjectLayer layer, SceneColor requested, SceneColor original, bool stroke)
    {
        var displayed = InspectorColor(layer, original, stroke);
        var property = stroke ? AnimationProperty.STROKE : AnimationProperty.FILL;
        if (requested == displayed)
        {
            return original;
        }
        if (AnimationTarget is { } target && (target.IsKeyframe || layer.Tracks.Any(track => track.Property == property)))
        {
            document = AnimationEditOperations.SetValue(document, target, property, requested);
            return original;
        }
        return requested;
    }

    private double PrepareStrokeWidth(ref ProjectDocument document, ProjectLayer layer, double baseValue, string text)
    {
        var original = InspectorValue(layer, AnimationProperty.STROKE_WIDTH, baseValue);
        var requested = ReadNumber(text, original, "StrokeWidth", "StrokeWidthInput");
        if (requested != original && AnimationTarget is { } target && (target.IsKeyframe || layer.Tracks.Any(track => track.Property == AnimationProperty.STROKE_WIDTH)))
        {
            document = AnimationEditOperations.SetValue(document, target, AnimationProperty.STROKE_WIDTH, requested);
            return baseValue;
        }
        return requested == original ? baseValue : requested;
    }

    private double PrepareStyleAnimationNumber(ref ProjectDocument document, ProjectLayer layer,
        AnimationProperty property, double baseValue, string text, string label)
    {
        var original = InspectorValue(layer, property, baseValue);
        var requested = ReadNumber(text, original, label, label + "Input");
        if (requested != original && AnimationTarget is { } target &&
            (target.IsKeyframe || layer.Tracks.Any(track => track.Property == property)))
        {
            document = AnimationEditOperations.SetValue(document, target, property, requested);
            return baseValue;
        }
        return requested == original ? baseValue : requested;
    }

    private void RefreshEditingTargetLabel()
    {
        ViewModel.Effects.EditTargetLabel = AnimationTarget is { } target
            ? $"{Localization.Get("Workbench." + (target.IsKeyframe ? "EditKeyframeTarget" : "EditPlayheadTarget"))} {TimelineTimeText.Format(target.LocalTime)}"
            : Localization.Get("Workbench.NoSelection");
    }
}
