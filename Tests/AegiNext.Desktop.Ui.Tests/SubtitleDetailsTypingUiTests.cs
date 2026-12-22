using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Layouts;
using AegiNext.Media.Playback;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class SubtitleDetailsTypingUiTests
{
    private const int SPACE_COUNT = 10;

    [AvaloniaFact]
    public void LongWhitespaceOnlyRowsMeasureAndDrawAtTheSameScale()
    {
        using var rich = new RichSubtitleEditor();
        var line = new SubtitleLine
        {
            Text = new string(' ', 4096) + new string('\n', 100),
            Style = new() { Alignment = TextAlignment.TOP_LEFT, FontSize = 32, WrapMode = SubtitleWrapMode.NO_WRAP }
        };
        var document = new ProjectDocument
        {
            Subtitles = [line],
            Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
        };
        rich.SetContent(document, line, AppContext.BaseDirectory);
        rich.Measure(new(320, double.PositiveInfinity));
        rich.Arrange(new(rich.DesiredSize));
        Assert.Null(rich.RenderDiagnostic);
        rich.SetSelection(4096, 4096);
        Assert.InRange(rich.CaretRectangle.Right, 300, rich.Bounds.Width);
        rich.SetSelection(line.Text.Length, line.Text.Length);
        Assert.InRange(rich.CaretRectangle.Bottom, 12, rich.Bounds.Height);
        Assert.Equal(120, rich.DesiredSize.Height);
    }

    [AvaloniaFact]
    public async Task SubtitleListIndentationReachesTheLivePreviewAndRemainsVisibleInDetailsAfterCommit()
    {
        await using var context = new MainWindowTestContext();
        var id = Prepare(context, "AA");
        context.Window.Layouts.Activate(WorkbenchPanelIds.SUBTITLES);
        Flush(context.Window);
        var list = UiTestActions.Find<ListBox>(context.Window, "SubtitleList");
        var input = list.GetVisualDescendants().OfType<TextBox>().Single(box =>
            box.AcceptsReturn && box.DataContext is SubtitleRow row && row.Id == id);
        Assert.True(input.Focus());
        input.CaretIndex = 1;
        UiTestActions.Press(context.Window, Key.Enter, RawInputModifiers.Shift);
        context.Window.KeyTextInput(new string(' ', SPACE_COUNT));
        Flush(context.Window);
        var expected = "A\n" + new string(' ', SPACE_COUNT) + "A";
        Assert.Equal(expected, input.Text);
        Assert.Equal(expected, context.Session.PreviewDocument.Subtitles[0].Text);
        Assert.Equal("AA", context.Session.DocumentSnapshot.Subtitles[0].Text);
        Assert.True(context.Session.TryCommitDrafts());
        Assert.Equal(expected, context.Session.DocumentSnapshot.Subtitles[0].Text);
        var (host, rich) = await OpenAsync(context);
        Assert.Equal(expected, rich.Text);
        UiTestActions.Press(host, Key.Home);
        UiTestActions.Press(host, Key.Right);
        var firstLineEnd = rich.CaretRectangle;
        UiTestActions.Press(host, Key.End);
        Assert.True(rich.CaretRectangle.Left > firstLineEnd.Left);
        Assert.True(rich.CaretRectangle.Top > firstLineEnd.Top);
        Assert.InRange(rich.CaretRectangle.Right, 0, rich.Bounds.Width);
    }

    [AvaloniaFact]
    public async Task EachSpaceMovesTheCaretWithoutStartingPlaybackAndCanBeSelectedAfterANewline()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var (host, rich) = await OpenAsync(context, "A");
        UiTestActions.Press(host, Key.End);
        UiTestActions.Press(host, Key.Enter);
        Flush(host);
        Assert.Equal("A\n", rich.Text);
        var lineStart = rich.CaretRectangle;
        Assert.InRange(lineStart.Bottom, 0, rich.Bounds.Height);
        var previous = lineStart;
        for (var count = 1; count <= SPACE_COUNT; count++)
        {
            host.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            host.KeyTextInput(" ");
            host.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            Flush(host);
            Assert.Null(rich.RenderDiagnostic);
            Assert.Equal(VideoPlaybackState.PAUSED, context.Controller.Snapshot.State);
            Assert.Equal("A\n" + new string(' ', count), rich.Text);
            Assert.Equal((rich.Text.Length, rich.Text.Length), (rich.SelectionStart, rich.SelectionEnd));
            var caret = rich.CaretRectangle;
            Assert.True(caret.Left > previous.Left);
            Assert.InRange(caret.Right, 0, rich.Bounds.Width);
            Assert.InRange(caret.Bottom, 0, rich.Bounds.Height);
            previous = caret;
        }
        host.KeyTextInput("B");
        UiTestActions.Press(host, Key.Left);
        Flush(host);
        var expected = "A\n" + new string(' ', SPACE_COUNT) + "B";
        Assert.Equal(expected, context.Session.PreviewDocument.Subtitles[0].Text);
        var afterIndent = rich.CaretRectangle;
        for (var index = 0; index < SPACE_COUNT; index++)
        {
            UiTestActions.Press(host, Key.Left, RawInputModifiers.Shift);
        }
        Assert.Equal((2 + SPACE_COUNT, 2), (rich.SelectionStart, rich.SelectionEnd));
        Assert.True(rich.CaretRectangle.Left < afterIndent.Left);
        Assert.InRange(rich.CaretRectangle.Left, 0, rich.Bounds.Width);
        UiTestActions.Press(host, Key.Back);
        Assert.Equal("A\nB", rich.Text);
        Assert.True(context.Session.Details.TryCommit());
        Assert.Equal("A\nB", context.Session.DocumentSnapshot.Subtitles[0].Text);
    }

    [AvaloniaFact]
    public async Task ToolbarRestoresFocusAndTypingKeepsFormattingUntilTheUserMovesTheCaret()
    {
        await using var context = new MainWindowTestContext();
        var (host, rich) = await OpenAsync(context, "ab");
        var original = context.Session.DocumentSnapshot;
        UiTestActions.Press(host, Key.Right);
        var bold = UiTestActions.Find<ToggleButton>(host, "BoldSelectionButton");
        UiTestActions.Click(host, bold);
        Assert.True(bold.IsChecked);
        Assert.Same(rich, host.FocusManager.GetFocusedElement());
        Assert.Same(original, context.Session.DocumentSnapshot);
        Assert.Equal(original.Subtitles[0], context.Session.Details.Line);
        Assert.False(context.Session.Editor.CanUndo);
        host.KeyTextInput("x");
        host.KeyTextInput(" ");
        UiTestActions.Press(host, Key.Enter);
        host.KeyTextInput("y");
        Flush(host);
        Assert.True(bold.IsChecked);
        Assert.Equal("ax \nyb", rich.Text);
        Assert.False(context.Session.Editor.CanUndo);
        UiTestActions.Press(host, Key.Right);
        Assert.False(bold.IsChecked);
        host.KeyTextInput("z");
        Assert.True(context.Session.Details.TryCommit());
        var edited = Assert.Single(context.Session.DocumentSnapshot.Subtitles);
        Assert.Equal("ax \nybz", edited.Text);
        var span = Assert.Single(edited.InlineSpans);
        Assert.Equal((1, 4), (span.Utf16Start, span.Utf16Length));
        Assert.True(span.Style.Bold);
        Assert.False(edited.Style.Bold);
        var primary = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        UiTestActions.Press(host, Key.Z, primary);
        Flush(host);
        Assert.Same(original, context.Session.DocumentSnapshot);
        Assert.Equal("ab", rich.Text);
        Assert.False(context.Session.Editor.CanUndo);
        UiTestActions.Press(host, Key.Z, primary | RawInputModifiers.Shift);
        Flush(host);
        Assert.Equal(edited.Text, rich.Text);
        Assert.Equal(edited, context.Session.Details.Line);
    }

    [AvaloniaFact]
    public async Task EmptyCueKeepsAllThreeTypingStylesThroughImePreeditCancellationAndCommit()
    {
        await using var context = new MainWindowTestContext();
        var (host, rich) = await OpenAsync(context, string.Empty);
        var original = context.Session.DocumentSnapshot;
        UiTestActions.Click(host, "BoldSelectionButton");
        var size = UiTestActions.Find<NumericDraftInput>(host, "SelectionFontSizeInput");
        Assert.True(size.IsEffectivelyEnabled);
        size.RawText = "72";
        var target = UiTestActions.Find<ComboBox>(host, "SubtitleVisualStateInput");
        target.SelectedIndex = 1;
        Flush(host);
        var stroke = UiTestActions.Find<NumericDraftInput>(host, "SelectionStrokeWidthInput");
        Assert.True(stroke.IsEffectivelyEnabled);
        stroke.RawText = "5.25";
        target.SelectedIndex = 2;
        Flush(host);
        var fill = UiTestActions.Find<ColorDraftInput>(host, "SelectionFillInput");
        Assert.True(fill.IsEffectivelyEnabled);
        var red = new SceneColor(1, 0, 0);
        fill.Draft!.SetValue(red);
        target.SelectedIndex = 0;
        Flush(host);
        Assert.Equal("72", size.RawText);
        Assert.True(UiTestActions.Find<ToggleButton>(host, "BoldSelectionButton").IsChecked);
        Assert.True(rich.Focus());
        var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
        rich.RaiseEvent(request);
        var ime = Assert.IsType<RichSubtitleInputMethodClient>(request.Client);
        ime.SetPreeditText("字", 1);
        Flush(host);
        var projected = ime.CursorRectangle;
        Assert.Null(rich.RenderDiagnostic);
        Assert.Empty(ime.SurroundingText);
        ime.SetPreeditText(null);
        Assert.Equal(original.Subtitles[0], context.Session.Details.Line);
        Assert.Same(original, context.Session.DocumentSnapshot);
        Assert.False(context.Session.Editor.CanUndo);
        ime.SetPreeditText("字", 1);
        host.KeyTextInput("字");
        Flush(host);
        Assert.Equal(projected, ime.CursorRectangle);
        Assert.True(context.Session.Details.TryCommit());
        var edited = Assert.Single(context.Session.DocumentSnapshot.Subtitles);
        Assert.Equal("字", edited.Text);
        var body = Assert.Single(edited.InlineSpans).Style;
        Assert.True(body.Bold);
        Assert.Equal(72, body.FontSize);
        var appearance = Assert.Single(edited.KaraokeStyleSpans);
        Assert.Equal(5.25, appearance.InactiveStyle!.StrokeWidth);
        Assert.Equal(red, appearance.ActiveStyle!.Fill);
        Assert.Empty(edited.Karaoke);
        Assert.Empty(edited.InactiveKaraoke);
        Assert.Null(edited.KaraokeStyle);
        Assert.True(context.Session.Editor.Undo());
        Assert.Same(original, context.Session.DocumentSnapshot);
        Assert.False(context.Session.Editor.CanUndo);
    }

    [AvaloniaFact]
    public async Task ClearingAtTheCaretLetsPastedTextUseTheBaseStyleBetweenTwoBoldLetters()
    {
        await using var context = new MainWindowTestContext();
        var (host, rich) = await OpenAsync(context, "ab");
        rich.SetSelection(0, 2);
        UiTestActions.Click(host, "BoldSelectionButton");
        var styled = context.Session.DocumentSnapshot;
        Assert.True(Assert.Single(styled.Subtitles[0].InlineSpans).Style.Bold);
        rich.SetSelection(1, 1);
        UiTestActions.Click(host, "ClearSelectionStyleButton");
        Assert.False(UiTestActions.Find<ToggleButton>(host, "BoldSelectionButton").IsChecked);
        Assert.Same(styled, context.Session.DocumentSnapshot);
        Assert.True(rich.Focus());
        var clipboard = host.Clipboard!;
        await clipboard.SetTextAsync("X\r\n  Y");
        try
        {
            UiTestActions.Press(host, Key.V, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
            Flush(host);
            Assert.Equal("aX\n  Yb", rich.Text);
            Assert.True(context.Session.Details.TryCommit());
            var edited = Assert.Single(context.Session.DocumentSnapshot.Subtitles);
            Assert.Equal(rich.Text, edited.Text);
            Assert.Equal(2, edited.InlineSpans.Length);
            Assert.Equal(0, edited.InlineSpans[0].Utf16Start);
            Assert.Equal(edited.Text.Length - 1, edited.InlineSpans[1].Utf16Start);
            Assert.All(edited.InlineSpans, span =>
            {
                Assert.Equal(1, span.Utf16Length);
                Assert.True(span.Style.Bold);
            });
            Assert.True(context.Session.Editor.Undo());
            Assert.Same(styled, context.Session.DocumentSnapshot);
        }
        finally
        {
            await clipboard.ClearAsync();
        }
    }

    private static Guid Prepare(MainWindowTestContext context, string text)
    {
        var editor = context.Session.Editor;
        var id = editor.AddSubtitle(new(0), new(4), text);
        editor.UpdateSubtitle(id, line => line with
        {
            Style = new() { Alignment = TextAlignment.TOP_LEFT, FontSize = 32, WrapMode = SubtitleWrapMode.NO_WRAP }
        });
        editor.Reset(editor.Snapshot);
        context.Session.SelectCue(id);
        return id;
    }

    private static async Task<(Window Host, RichSubtitleEditor Rich)> OpenAsync(MainWindowTestContext context, string? text = null)
    {
        if (text is not null)
        {
            Prepare(context, text);
        }
        var host = await context.OpenFloatingSubtitleDetailsAsync();
        host.Width = 950;
        host.Height = 1200;
        Flush(host);
        var rich = UiTestActions.Find<RichSubtitleEditor>(host, "RichSubtitleInput");
        Assert.True(rich.Focus());
        return (host, rich);
    }

    private static void Flush(Window host)
    {
        Dispatcher.UIThread.RunJobs();
        host.UpdateLayout();
    }
}
