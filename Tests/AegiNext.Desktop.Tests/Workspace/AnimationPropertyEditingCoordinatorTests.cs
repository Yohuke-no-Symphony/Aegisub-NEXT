using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Tests.Workspace;

/// <summary>Verify the edit status of shared animation properties, target identities, and draft transactions.</summary>
[Collection("Workspace session")]
public sealed class AnimationPropertyEditingCoordinatorTests
{
    /// <summary>For projects with the same attribute targets, the state is reused. The invalid drafts are refreshed and retained, and no modifications are made to the project.</summary>
    [Fact]
    public async Task SameTargetReusesTheRowAndInspectorRefreshPreservesInvalidDraftWithoutWritingTheProject()
    {
        var document = CreateDocument();
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        session.SelectCue(document.Subtitles[0].Id);
        var target = new AnimationTrackTarget(AnimationProperty.FONT_SIZE);
        var row = session.PropertyEditing.GetRow(document.Layers[0].Id, target);
        var original = context.Editor.Snapshot;
        row.BeginEdit("effects");
        row.X.RawText = "unfinished";

        session.RefreshEffectsInspectorTarget();

        var refreshed = session.PropertyEditing.GetRow(document.Layers[0].Id, target);
        Assert.Same(row, refreshed);
        Assert.Same(row.X, refreshed.X);
        Assert.Equal("unfinished", refreshed.X.RawText);
        Assert.True(row.HasDraft);
        Assert.True(session.PropertyEditing.HasDrafts);
        Assert.Same(row, session.PropertyEditing.FindRow(row.XFieldKey));
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
        row.Restore(row.XFieldKey);
        Assert.False(session.PropertyEditing.HasDrafts);
    }

    /// <summary>Properties with the same name on different nodes have independent identities and do not share the draft.</summary>
    [Fact]
    public async Task NodeTargetsUseDistinctRowsAndFieldKeysIncludingTheirNodeIdentity()
    {
        var first = new MaskNode { Position = new(10, 20) };
        var second = new MaskNode { Position = new(30, 40) };
        var document = CreateDocument(new VectorClipMask { Contours = [new() { Nodes = [first, second] }] });
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        session.SelectCue(document.Subtitles[0].Id);
        var firstTarget = new AnimationTrackTarget(AnimationProperty.MASK_NODE_POSITION, first.Id);
        var secondTarget = firstTarget with { NodeId = second.Id };
        var firstRow = session.PropertyEditing.GetRow(document.Layers[0].Id, firstTarget);
        var secondRow = session.PropertyEditing.GetRow(document.Layers[0].Id, secondTarget);

        Assert.NotSame(firstRow, secondRow);
        Assert.NotSame(firstRow.X, secondRow.X);
        Assert.NotEqual(firstRow.FieldKey, secondRow.FieldKey);
        Assert.NotEqual(firstRow.XFieldKey, secondRow.XFieldKey);
        Assert.Contains(first.Id.ToString("N"), firstRow.FieldKey);
        Assert.Contains(second.Id.ToString("N"), secondRow.FieldKey);
        Assert.Equal(firstTarget, firstRow.Target);
        Assert.Equal(secondTarget, secondRow.Target);
        firstRow.BeginEdit("masks");
        firstRow.X.RawText = "75";

        Assert.Equal("30", secondRow.X.RawText);
        Assert.Same(firstRow, session.PropertyEditing.FindRow(firstRow.XFieldKey));
        Assert.Same(secondRow, session.PropertyEditing.FindRow(secondRow.XFieldKey));
        Assert.Same(document, context.Editor.Snapshot);
        firstRow.Restore(firstRow.XFieldKey);
    }

    /// <summary>Merge and commit multiple attributes from different panel sources. Restore the source snapshot at once.</summary>
    [Fact]
    public async Task TwoPropertyDraftsCommitOnceAndOneUndoRestoresBothValuesAndTheOriginalSnapshot()
    {
        var document = CreateDocument();
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        session.SelectCue(document.Subtitles[0].Id);
        var font = session.PropertyEditing.GetRow(document.Layers[0].Id, new(AnimationProperty.FONT_SIZE));
        var position = session.PropertyEditing.GetRow(document.Layers[0].Id, new(AnimationProperty.MASK_POSITION));
        font.BeginEdit("effects");
        font.X.RawText = "72";
        position.BeginEdit("masks");
        position.X.RawText = "12";
        position.Y.RawText = "34";
        var preview = session.PreviewDocument;

        Assert.Equal(72, preview.Subtitles[0].Style.FontSize);
        Assert.Equal(new ScenePoint(12, 34), preview.Layers[0].Mask!.Transform.Position);
        Assert.Same(document, context.Editor.Snapshot);
        Assert.True(session.TryCommitDrafts());

        Assert.Equal(72, context.Editor.Snapshot.Subtitles[0].Style.FontSize);
        Assert.Equal(new ScenePoint(12, 34), context.Editor.Snapshot.Layers[0].Mask!.Transform.Position);
        Assert.False(session.PropertyEditing.HasDrafts);
        Assert.Equal("Commit workspace drafts", context.Editor.UndoLabel);
        Assert.True(context.Editor.Undo());
        Assert.Same(document, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>Restoring only vector X cannot resolve the frozen source where Y's draft still exists, nor can it bypass document conflicts.</summary>
    [Fact]
    public async Task RestoringOneVectorComponentKeepsTheRemainingDraftBoundToItsSource()
    {
        var document = CreateDocument();
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        session.SelectCue(document.Subtitles[0].Id);
        var row = session.PropertyEditing.GetRow(document.Layers[0].Id, new(AnimationProperty.MASK_POSITION));
        row.BeginEdit("effects");
        row.X.RawText = "unfinished";
        row.Y.RawText = "34";
        var frozenTarget = session.SceneEditing.DraftTarget;
        session.Details.EditText(0, 0, "Edited ");
        Assert.True(session.Details.TryCommit());
        var afterDetails = context.Editor.Snapshot;
        try
        {
            row.Restore(row.XFieldKey);

            Assert.Equal("0", row.X.RawText);
            Assert.Equal("34", row.Y.RawText);
            Assert.True(row.HasDraft);
            Assert.Same(frozenTarget, session.SceneEditing.DraftTarget);
            row.X.RawText = "12";
            Assert.False(session.TryCommitDrafts(false));
            Assert.Same(afterDetails, context.Editor.Snapshot);
            Assert.Equal("12", row.X.RawText);
            Assert.Equal("34", row.Y.RawText);
        }
        finally
        {
            row.Restore(row.XFieldKey);
            row.Restore(row.YFieldKey);
        }
    }

    /// <summary>After a node is deleted, the corresponding attribute status is cleared. The cleanup process does not result in any records being written to the project or added as a cancellation record.</summary>
    [Fact]
    public async Task RemovingANodeEvictsItsCachedRowsWithoutAnotherProjectWrite()
    {
        var first = new MaskNode { Position = new(10, 20) };
        var second = new MaskNode { Position = new(30, 40) };
        var document = CreateDocument(new VectorClipMask { Contours = [new() { Nodes = [first, second] }] });
        await using var context = new WorkspaceSessionTestContext(document);
        await context.InitializeAsync();
        var session = context.Session;
        session.SelectCue(document.Subtitles[0].Id);
        var row = session.PropertyEditing.GetRow(document.Layers[0].Id, new(AnimationProperty.MASK_NODE_POSITION, first.Id));
        context.Editor.RemoveClipMaskNode(document.Layers[0].Id, first.Id);
        var removed = context.Editor.Snapshot;

        session.RefreshEffectsInspectorTarget();

        Assert.Null(session.PropertyEditing.FindRow(row.XFieldKey));
        Assert.Same(removed, context.Editor.Snapshot);
        Assert.False(session.PropertyEditing.HasDrafts);
        Assert.True(context.Editor.Undo());
        Assert.Same(document, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    private static ProjectDocument CreateDocument(ClipMask? mask = null)
    {
        var subtitle = new SubtitleLine { End = new(5), Text = "Shared property editing" };
        return new()
        {
            Subtitles = [subtitle],
            Layers =
            [
                new()
                {
                    Kind = LayerKind.SUBTITLE,
                    SubtitleId = subtitle.Id,
                    End = subtitle.End,
                    Mask = mask ?? new RectangleClipMask { TopLeft = new(10, 20), BottomRight = new(400, 300) }
                }
            ]
        };
    }
}
