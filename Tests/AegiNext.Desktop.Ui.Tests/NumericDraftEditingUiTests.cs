using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Workspace.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class NumericDraftEditingUiTests
{
    [AvaloniaTheory]
    [InlineData("styles", "FontSizeInput")]
    [InlineData("export", "QualityInput")]
    public async Task InvalidRawNumericInputPreventsPresetSwitchAndPreservesInput(string panelId, string fieldName)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var window = context.Window;
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.ADD_SUBTITLE);
        window.Layouts.Activate(panelId);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var input = UiTestActions.Find<NumericDraftInput>(window, fieldName);
        input.BringIntoView();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var box = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
        Assert.True(box.Focus());
        box.Text = "7e-";
        Dispatcher.UIThread.RunJobs();
        var snapshot = window.DocumentSnapshot;
        var layoutRoot = window.Layouts.Root;
        var presetId = window.Layouts.CurrentPresetId;

        Assert.False(await window.Layouts.ApplyPresetAsync(WorkspaceLayoutPresets.TIMING));
        Dispatcher.UIThread.RunJobs();
        Assert.Same(snapshot, window.DocumentSnapshot);
        Assert.Same(layoutRoot, window.Layouts.Root);
        Assert.Equal(presetId, window.Layouts.CurrentPresetId);
        Assert.Equal("7e-", input.RawText);
        Assert.Equal("7e-", box.Text);
        Assert.Equal(panelId, window.ViewModel.InvalidPanelId);
        Assert.Equal(fieldName, window.ViewModel.InvalidFieldKey);
        input.RawText = fieldName == "FontSizeInput" ? "64" : "20";
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.ViewModel.TryCommitDrafts());
    }

    [AvaloniaTheory]
    [InlineData("PositionXInput", "7e-")]
    [InlineData("OpacityInput", "2")]
    public async Task InvalidEffectNumberRestoresCommittedValueAndAllowsLayoutSwitch(string fieldName, string invalidText)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var window = context.Window;
        var cue = await UiTestActions.CreateSubtitleAsync(context);
        var snapshot = context.Session.DocumentSnapshot;
        context.Session.Editor.Reset(snapshot);
        context.Session.SelectCue(cue);
        window.Layouts.Activate(WorkbenchPanelIds.EFFECTS);
        var input = fieldName == "OpacityInput"
            ? UiTestActions.PropertyInput(window, AnimationProperty.OPACITY)
            : UiTestActions.Find<NumericDraftInput>(window, fieldName);
        input.BringIntoView();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var box = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
        var previousText = input.RawText;
        var lastLogged = context.Session.Journal.Entries.LastOrDefault()?.Sequence ?? 0;

        try
        {
            Assert.True(box.Focus());
            UiTestActions.Press(window, Key.A, RawInputModifiers.Control);
            window.KeyTextInput(invalidText);
            Assert.Equal(invalidText, input.RawText);
            Assert.True(await window.Layouts.ApplyPresetAsync(WorkspaceLayoutPresets.TIMING));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(WorkspaceLayoutPresets.TIMING, window.Layouts.CurrentPresetId);
            Assert.Same(snapshot, context.Session.DocumentSnapshot);
            Assert.False(context.Session.Editor.CanUndo);
            Assert.False(context.Session.HasProjectDrafts);
            Assert.Equal(previousText, input.RawText);
            Assert.Equal(previousText, box.Text);
            Assert.False(box.IsFocused);
            Assert.Null(context.Session.LastError);
            Assert.Null(context.ViewModel.InvalidFieldKey);
            Assert.Single(context.Session.Journal.Entries, entry => entry.Sequence > lastLogged && entry.Level == WorkbenchLogLevel.WARNING &&
                entry.Message == Localization.Get("Workbench.EffectNumericInputRestored"));
        }
        finally
        {
            input.RawText = previousText;
            context.Session.TryCommitDrafts(false);
        }
    }

    [AvaloniaFact]
    public async Task ValidRawFontSizeIsParsedCommittedAndRestoredByUndo()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var window = context.Window;
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.ADD_SUBTITLE);
        window.Layouts.Activate(WorkbenchPanelIds.STYLES);
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var original = Assert.Single(window.DocumentSnapshot.Subtitles).Style.FontSize;
        var input = UiTestActions.Find<NumericDraftInput>(window, "FontSizeInput");
        input.BringIntoView();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var box = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
        Assert.True(box.Focus());
        box.Text = "72.5";
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.ViewModel.TryCommitDrafts());
        Assert.Equal(72.5, Assert.Single(window.DocumentSnapshot.Subtitles).Style.FontSize);
        window.GetCommand(WorkbenchCommand.UNDO).Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(original, Assert.Single(window.DocumentSnapshot.Subtitles).Style.FontSize);
        Assert.Equal((decimal)original, input.Value);
    }
}
