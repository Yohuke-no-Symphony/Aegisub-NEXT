using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.I18n;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class FormulaIntegrationUiTests
{
    [AvaloniaFact]
    public async Task InlineBounceKeepsBothEndsOfTheHoldInSyncAndPersistsAnUnfinishedExpression()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await context.Initialization;
        var window = new EffectDesignerWindow(context, null);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var session = window.Session;
            UiTestActions.Click(window, "Add_bounce");
            UiTestActions.Find<ComboBox>(window, "FormulaHold").SelectedIndex = 4;
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("at 0.4 position offset(0, -20) hold", session.ValidSource);
            Assert.Contains("at 0.6 position offset(0, -20) ease-in", session.ValidSource);
            UiTestActions.Find<TextBox>(window, "FormulaTerm_0").Text = "38";
            Assert.True(session.CanRun, session.Status);
            Assert.Contains("at 0.4 position offset(0, -38) hold", session.ValidSource);
            Assert.Contains("at 0.6 position offset(0, -38) ease-in", session.ValidSource);
            UiTestActions.Click(window, "FormulaTextMode");
            var expr = UiTestActions.Find<TextBox>(window, "FormulaInput");
            var previous = session.ValidSource;
            expr.Text = "group.index +";
            Assert.False(session.CanRun);
            Assert.Equal(previous, session.ValidSource);
            Assert.True(await window.FlushAsync());
            var reopened = await session.Store.LoadAsync(session.Document.WorkId);
            var draft = Assert.Single(reopened.Drafts);
            Assert.Equal(reopened.Nodes.Walk().Single(n => n.Text.Contains("0.4 position", StringComparison.Ordinal)).Id, draft.Key);
            Assert.EndsWith("group.index +", draft.Value);
            var locate = window.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Localization.Get("EffectDesigner.Locate")));
            UiTestActions.Click(window, locate);
            var recovered = UiTestActions.Find<TextBox>(window, "FormulaInput");
            Assert.Equal("group.index +", recovered.Text);
            Assert.True(recovered.Focus());
            UiTestActions.Press(window, Key.Escape);
            Assert.Empty(session.Document.Drafts);
            Assert.True(session.CanRun, session.Status);
            Assert.Equal("-38", recovered.Text);
            Assert.Equal(previous, session.ValidSource);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaFact]
    public async Task TimingAndKeyframeChoicesCreateExecutableV3WithoutTypingDirectives()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await context.Initialization;
        var window = new EffectDesignerWindow(context, null);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var session = window.Session;
            UiTestActions.Find<ComboBox>(window, "FormulaTime").SelectedIndex = 1;
            Assert.Equal("segment motion flex 1 cycle 300ms pingpong", session.Selected!.Text);
            UiTestActions.Click(window, "Formula_cycle");
            Assert.Equal("segment motion flex 1", session.Selected!.Text);
            UiTestActions.Click(window, "Add_at");
            UiTestActions.Find<ComboBox>(window, "FormulaProperty").SelectedIndex = 0;
            UiTestActions.Find<ComboBox>(window, "FormulaMode").SelectedIndex = 1;
            UiTestActions.Find<ComboBox>(window, "FormulaInterpolation").SelectedIndex = 5;
            UiTestActions.Find<ComboBox>(window, "FormulaSlot").SelectedIndex = 2;
            UiTestActions.Find<TextBox>(window, "FormulaTerm_").Text = "-17";
            Assert.Equal("at 0 position offset(0, -17) power(2)", session.Selected!.Text);
            Assert.Equal(session.Selected.Text, UiTestActions.Find<TextBox>(window, "BlockText").Text);
            UiTestActions.Click(window, "Add_at");
            UiTestActions.Find<ComboBox>(window, "FormulaProperty").SelectedIndex = 0;
            UiTestActions.Find<TextBox>(window, "FormulaTerm_").Text = "1";
            Assert.Equal("at 1 position base", session.Selected!.Text);
            Assert.True(session.CanRun, session.Status);
            UiTestActions.Click(window, "Add_var");
            UiTestActions.Find<TextBox>(window, "FormulaIdentifier").Text = "speed";
            UiTestActions.Find<ComboBox>(window, "FormulaType").SelectedIndex = 1;
            Assert.Equal("var speed = 100ms", session.Selected!.Text);
            Assert.True(session.CanRun, session.Status);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
