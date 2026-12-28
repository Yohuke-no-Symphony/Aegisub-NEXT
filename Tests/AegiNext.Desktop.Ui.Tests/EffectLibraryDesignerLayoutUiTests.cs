using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.Shortcuts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectLibraryDesignerLayoutUiTests
{
    [AvaloniaFact]
    public async Task ScriptAndPaletteSearchAlignAndCompactBrowserCanReopenWithoutLosingTheDraft()
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        await context.Session.EffectScripts.Completion;
        await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY);
        var library = Assert.Single(context.Window.OwnedWindows.OfType<EffectLibraryWindow>());
        library.Width = 1388;
        await UiTestActions.AddLibraryEntryAsync(library, "AddEffectScriptButton", "A long name for a test effect");
        UiTestActions.Click(library, "VisualMode");
        var page = UiTestActions.Find<EffectScriptLibraryView>(library, "EffectsView");
        var editor = Assert.IsType<EffectDesignerView>(UiTestActions.Find<ContentControl>(page, "VisualHost").Content);
        var browser = UiTestActions.Find<LibraryBrowser>(page, "Browser");
        var open = UiTestActions.Find<Button>(editor, "ShowScriptList");
        var name = UiTestActions.Find<Button>(editor, "RenameWork");
        var canvas = UiTestActions.Find<BlockCanvas>(editor, "Blocks");
        double Top(Control control) => control.TranslatePoint(default, page)!.Value.Y;
        Assert.True(browser.IsEffectivelyVisible);
        Assert.False(open.IsEffectivelyVisible);
        Assert.True(name.IsEffectivelyVisible);
        Assert.Equal(library.ViewModel.Effects.Name, UiTestActions.Find<TextBlock>(editor, "WorkName").Text);
        Assert.False(UiTestActions.Find<ScrollViewer>(editor, "CrumbScroll").IsEffectivelyVisible);
        Assert.InRange(Top(canvas), 40, 48);
        Assert.Equal(Top(UiTestActions.Find<TextBox>(browser, "ResourceSearch")), Top(UiTestActions.Find<TextBox>(editor, "Search")));
        Assert.Equal(Top(UiTestActions.Find<Button>(browser, "PersonalScripts")), Top(UiTestActions.Find<Button>(editor, "VisualMode")));

        library.Width = 940;
        library.Height = 620;
        Dispatcher.UIThread.RunJobs();
        library.UpdateLayout();
        Assert.True(open.IsEffectivelyVisible);
        Assert.False(browser.IsEffectivelyVisible);
        Assert.InRange(Top(canvas), 40, 48);
        Assert.True(canvas.Bounds.Width > 450);
        Assert.True(canvas.Bounds.Height > 420);
        UiTestActions.Click(library, open);
        Assert.True(browser.IsEffectivelyVisible);
        UiTestActions.Press(library, Key.Escape);
        Assert.False(browser.IsEffectivelyVisible);
        UiTestActions.Click(library, open);
        var center = canvas.TranslatePoint(new Point(canvas.Bounds.Width / 2, canvas.Bounds.Height / 2), library)!.Value;
        library.MouseDown(center, MouseButton.Left);
        library.MouseUp(center, MouseButton.Left);
        Assert.False(browser.IsEffectivelyVisible);
        Assert.True(library.ViewModel.Effects.IsVisualMode);
        Assert.Same(editor, UiTestActions.Find<ContentControl>(page, "VisualHost").Content);
        UiTestActions.Click(library, open);
        UiTestActions.Click(library, "BuiltInScripts");
        await library.ViewModel.Effects.SelectionCompletion;
        Assert.True(library.ViewModel.Effects.IsBuiltInPage);
        Assert.False(library.ViewModel.Effects.IsVisualMode);
        Assert.True(browser.IsEffectivelyVisible);
        Assert.True(UiTestActions.Find<Button>(page, "CopyToPersonalButton").IsEffectivelyVisible);
        UiTestActions.Click(library, "PersonalScripts");
        await library.ViewModel.Effects.SelectionCompletion;
        UiTestActions.Click(library, "VisualMode");
        Assert.True(open.IsEffectivelyVisible);
        library.Width = 1388;
        Dispatcher.UIThread.RunJobs();
        library.UpdateLayout();
        Assert.True(browser.IsEffectivelyVisible);
        Assert.False(open.IsEffectivelyVisible);
        UiTestActions.Click(library, "ScriptMode");
        Assert.True(UiTestActions.Find<TextBox>(page, "EffectScriptNameInput").IsEffectivelyVisible);
    }
}
