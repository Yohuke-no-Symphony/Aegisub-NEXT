using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Tests.Workspace;

[Collection("Workspace session")]
public sealed class SubtitleDetailsInsertionStyleTests
{
    [Fact]
    public async Task ThreeAppearancesStayLocalUntilTextIsInsertedAndRoundTripInOneEdit()
    {
        var line = new SubtitleLine { Text = "AB", End = new(4) };
        await using var context = new WorkspaceSessionTestContext(Document(line));
        await context.InitializeAsync();
        context.Session.SelectCue(line.Id);
        var original = context.Editor.Snapshot;
        var details = context.Session.Details;
        Assert.True(details.SetStyleSelection(1, 0));
        details.StyleDraft.FontSizeText = "77";
        Assert.False(context.Session.HasUnsavedChanges);
        details.ApplySelectionFormatting(1, 0, _ => new() { Bold = true });
        Assert.True(details.SelectionStyle().Bold);
        Assert.Equal(77, details.SelectionStyle().FontSize);
        Assert.True(details.SetVisualState(KaraokeVisualState.INACTIVE));
        details.HighlightDraft.StrokeWidthText = "5.25";
        Assert.True(details.SetVisualState(KaraokeVisualState.ACTIVE));
        details.HighlightDraft.Fill.SetValue(new(1, 0, 0));
        Assert.Equal(line, details.Line);
        Assert.True(details.TryCommit(), details.Error);
        Assert.True(details.SetVisualState(null));
        Assert.False(details.HasDrafts);
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);

        details.EditText(1, 0, "甲");
        Assert.True(details.SetStyleSelection(2, 0));
        details.EditText(2, 0, "\n    乙");
        Assert.Equal("A甲\n    乙B", details.Line!.Text);
        Assert.Same(original, context.Editor.Snapshot);
        Assert.True(details.TryCommit(), details.Error);
        var saved = ProjectStore.Deserialize(ProjectStore.Serialize(context.Editor.Snapshot)).Subtitles[0];
        Assert.Equal(details.Line.Text, saved.Text);
        var body = Assert.Single(saved.InlineSpans);
        Assert.Equal((1, 7), (body.Utf16Start, body.Utf16Length));
        Assert.True(body.Style.Bold);
        Assert.Equal(77, body.Style.FontSize);
        var visual = Assert.Single(saved.KaraokeStyleSpans);
        Assert.Equal((1, 7), (visual.Utf16Start, visual.Utf16Length));
        Assert.Equal(new SceneColor(1, 0, 0), visual.ActiveStyle!.Fill);
        Assert.Equal(5.25, visual.InactiveStyle!.StrokeWidth);
        Assert.Empty(saved.Karaoke);
        Assert.Null(saved.KaraokeStyle);
        Assert.True(context.Editor.Undo());
        Assert.Same(original, context.Editor.Snapshot);
        Assert.False(details.SelectionStyle().Bold);
        Assert.True(context.Editor.Redo());
        Assert.Equal(saved.InlineSpans.ToArray(), details.Line!.InlineSpans.ToArray());
    }

    [Fact]
    public async Task UndoAndRedoResetTypingStylesEvenWhenTheSelectedCueIsUnchanged()
    {
        var line = new SubtitleLine { Text = "ab", End = new(4) };
        await using var context = new WorkspaceSessionTestContext(Document(line));
        await context.InitializeAsync();
        context.Session.SelectCue(line.Id);
        context.Editor.Apply("Rename project", document => document with { Name = "Renamed" });
        var details = context.Session.Details;
        foreach (var command in new[] { WorkbenchCommand.UNDO, WorkbenchCommand.REDO })
        {
            details.ApplySelectionFormatting(0, 0, _ => new() { Bold = true });
            Assert.True(details.SelectionStyle().Bold);
            await context.Session.ExecuteCommandAsync(command);
            Assert.False(details.SelectionStyle().Bold);
            Assert.Equal(line, details.Line);
        }
        Assert.Equal("Renamed", context.Editor.Snapshot.Name);
    }

    [Fact]
    public async Task TypoCorrectionKeepsTheTypingStyleButManualNavigationDiscardsIt()
    {
        var line = new SubtitleLine { Text = "ab", End = new(4) };
        await using var context = new WorkspaceSessionTestContext(Document(line));
        await context.InitializeAsync();
        context.Session.SelectCue(line.Id);
        var details = context.Session.Details;
        Assert.True(details.SetStyleSelection(1, 0));
        details.ApplySelectionFormatting(1, 0, _ => new() { Bold = true });
        Assert.True(details.EditText(1, 0, "错"));
        Assert.True(details.EditText(1, 1, ""));
        Assert.Equal(1, details.TextSelectionStart);
        Assert.True(details.SelectionStyle().Bold);
        Assert.True(details.EditText(1, 0, "对"));
        Assert.True(details.SetStyleSelection(3, 0));
        Assert.False(details.SelectionStyle().Bold);
        Assert.Equal("a对b", details.Line!.Text);
        Assert.True(Assert.Single(details.Line.InlineSpans).Style.Bold);
        Assert.False(context.Editor.CanUndo);
    }

    [Fact]
    public async Task ClearingAtTheCaretOverridesInheritanceAndMovingRestoresTheTargetStyle()
    {
        var line = new SubtitleLine
        {
            Text = "AB", End = new(4),
            InlineSpans = [new(1, 1, new() { Italic = true })],
            KaraokeStyleSpans = [new(1, 1, new() { StrokeWidth = 8 }, new() { StrokeWidth = 6 })]
        };
        await using var context = new WorkspaceSessionTestContext(Document(line));
        await context.InitializeAsync();
        context.Session.SelectCue(line.Id);
        var details = context.Session.Details;
        Assert.True(details.SetStyleSelection(2, 0));
        Assert.True(details.SelectionStyle().Italic);
        details.ClearSelectionStyle(2, 0);
        Assert.False(details.SelectionStyle().Italic);
        Assert.True(details.SetVisualState(KaraokeVisualState.ACTIVE));
        details.ApplyHighlightStyle(null);
        details.EditText(2, 0, "字");
        Assert.Null(KaraokeVisualStyleResolver.RangeStyleAt(details.Line!, 2, KaraokeVisualState.ACTIVE));
        Assert.Equal(6, KaraokeVisualStyleResolver.RangeStyleAt(details.Line!, 2, KaraokeVisualState.INACTIVE)!.StrokeWidth);
        Assert.Equal(line.InlineSpans, details.Line!.InlineSpans);
        Assert.True(details.SetStyleSelection(1, 0));
        Assert.True(details.SelectionStyle().Italic);
        Assert.Equal(8, details.HighlightStyle().StrokeWidth);
        details.Restore("All");
        Assert.Equal(line, details.Line);
        Assert.False(context.Editor.CanUndo);
    }

    [Fact]
    public async Task EmptyCueAcceptsIndividualFieldsAndInvalidInputCannotAdvanceTheCaret()
    {
        var line = new SubtitleLine { Text = "", End = new(4) };
        await using var context = new WorkspaceSessionTestContext(Document(line));
        await context.InitializeAsync();
        context.Session.SelectCue(line.Id);
        var details = context.Session.Details;
        details.StyleDraft.FontSizeText = "96";
        details.StyleDraft.LetterSpacingText = "-";
        Assert.True(details.CompleteInput(nameof(SubtitleDetailsStyleDraft.FontSizeText), false));
        Assert.Equal(96, details.SelectionStyle().FontSize);
        Assert.Equal("-", details.StyleDraft.LetterSpacingText);
        Assert.False(details.TryCommit());
        Assert.True(details.CompleteInput(nameof(SubtitleDetailsStyleDraft.LetterSpacingText), false));
        details.EditText(0, 0, "\ud800");
        Assert.NotNull(details.Error);
        Assert.Equal("", details.Line!.Text);
        details.EditText(0, 0, "字");
        Assert.Null(details.Error);
        Assert.Equal(96, Assert.Single(details.Line!.InlineSpans).Style.FontSize);
        Assert.False(context.Editor.CanUndo);
    }

    private static ProjectDocument Document(SubtitleLine line) => new()
    {
        Subtitles = [line],
        Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
    };
}
