using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class FormulaIntegrationUiTests
{
    [AvaloniaFact]
    public async Task InlineBounceKeepsBothEndsOfTheHoldInSyncAndRetainsAnUnfinishedExpressionOnTheCanvas()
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
            UiTestActions.Click(window, "FormulaToggle_2");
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
            Assert.False(await window.FlushAsync());
            var draft = Assert.Single(session.Document.Drafts);
            Assert.Equal(session.Document.Nodes.Walk().Single(n => n.Text.Contains("0.4 position", StringComparison.Ordinal)).Id, draft.Key);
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
            var cycle = UiTestActions.Find<CheckBox>(window, "Formula_cycle");
            Assert.Same(InspectorField(cycle), InspectorField(UiTestActions.Find<ToolbarToggleButton>(window, "FormulaToggle_1")));
            Assert.NotSame(InspectorField(cycle), InspectorField(UiTestActions.Find<CheckBox>(window, "Formula_pingpong")));
            UiTestActions.Click(window, "Formula_cycle");
            Assert.Equal("segment motion flex 1", session.Selected!.Text);
            UiTestActions.Click(window, "Add_at");
            UiTestActions.Find<ComboBox>(window, "FormulaProperty").SelectedIndex = 0;
            UiTestActions.Find<ComboBox>(window, "FormulaMode").SelectedIndex = 1;
            UiTestActions.Find<ComboBox>(window, "FormulaInterpolation").SelectedIndex = 5;
            var x = UiTestActions.Find<TextBox>(window, "DirectValue_1");
            var y = UiTestActions.Find<TextBox>(window, "DirectValue_2");
            Assert.Same(InspectorField(x), InspectorField(y));
            Assert.NotSame(InspectorField(x), InspectorField(UiTestActions.Find<ComboBox>(window, "FormulaInterpolation")));
            y.Text = "-17";
            Assert.Equal("at 0 position offset(0, -17) power(2)", session.Selected!.Text);
            Assert.Equal(session.Selected.Text, UiTestActions.Find<TextBox>(window, "BlockText").Text);
            UiTestActions.Click(window, "Add_at");
            UiTestActions.Find<ComboBox>(window, "FormulaProperty").SelectedIndex = 0;
            UiTestActions.Find<TextBox>(window, "DirectValue_0").Text = "100";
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

    private static Border InspectorField(Control control) =>
        Assert.Single(control.GetLogicalAncestors().OfType<Border>(), border => border.Classes.Contains("inspector-group"));

    [AvaloniaFact]
    public async Task ExitScaleSeparatesDefaultAndPreviewFromLocalValuesAndFormulaEdits()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await context.Initialization;
        var window = new EffectDesignerWindow(context, null, BuiltinEffectScripts.Get("pop-out").Source);
        try
        {
            window.Show();
            var session = window.Session;
            var work = session.Document;
            var last = work.Nodes.Walk().Last(n => n.Kind == "at");
            window.Editor.OpenDocument(work with { SelectedId = last.Id });
            var progress = UiTestActions.Find<TextBox>(window, "DirectValue_0");
            var property = UiTestActions.Find<ComboBox>(window, "FormulaProperty");
            var mode = UiTestActions.Find<ComboBox>(window, "FormulaMode");
            Assert.Equal("100", progress.Text);
            Assert.False(UiTestActions.Find<PropertySection>(window, "ScriptDirective").IsExpanded);
            var group = UiTestActions.Find<StackPanel>(window, "ParameterGroup_1");
            var source = UiTestActions.Find<ComboBox>(group, "ValueSource_1");
            Assert.Contains("scale", source.SelectedItem?.ToString());
            var fields = new Control[] { progress, property, mode, source };
            Assert.Distinct(fields.Select(InspectorField));
            var left = progress.TranslatePoint(default, window)!.Value.X;
            Assert.All(fields, field => Assert.Equal(left, field.TranslatePoint(default, window)!.Value.X));
            Assert.False(InspectorField(UiTestActions.Find<ComboBox>(window, "FormulaInterpolation")).IsVisible);
            var scaleField = InspectorField(source);
            Assert.Same(scaleField, InspectorField(UiTestActions.Find<ToolbarToggleButton>(window, "FormulaToggle_1")));
            var defaults = UiTestActions.Find<PropertyRowControl>(group, "ParameterDefault");
            var current = UiTestActions.Find<PropertyRowControl>(group, "ParameterPreview");
            Assert.Same(scaleField, InspectorField(defaults));
            var x = UiTestActions.Find<TextBlock>(defaults, "Value_X");
            var y = UiTestActions.Find<TextBlock>(defaults, "Value_Y");
            Assert.Equal("20%", x.Text);
            Assert.Equal("20%", y.Text);
            Assert.True(x.TranslatePoint(default, group)!.Value.X < y.TranslatePoint(default, group)!.Value.X);
            Assert.Equal(x.TranslatePoint(default, group)!.Value.Y, y.TranslatePoint(default, group)!.Value.Y);
            Assert.False(current.IsVisible);

            var inputs = window.GetVisualDescendants().OfType<EffectDesignerPreview>().Single().Inputs;
            var scale = inputs.Parameters!.Rows.Single(row => row.Name == "scale");
            scale.Choose(scale.Choices.Single(choice => choice.Label == "Half"));
            scale.X.RawText = "1";
            window.UpdateLayout();
            Assert.True(current.IsVisible);
            Assert.Same(scaleField, InspectorField(current));
            var previewX = UiTestActions.Find<TextBlock>(current, "Value_X");
            var previewY = UiTestActions.Find<TextBlock>(current, "Value_Y");
            Assert.Equal("100%", previewX.Text);
            Assert.Equal("50%", previewY.Text);
            Assert.Equal(x.TranslatePoint(default, group)!.Value.X, previewX.TranslatePoint(default, group)!.Value.X);
            Assert.Equal(y.TranslatePoint(default, group)!.Value.X, previewY.TranslatePoint(default, group)!.Value.X);
            Assert.Equal("20%", x.Text);
            Assert.Equal("20%", y.Text);
            Assert.False(session.Dirty);

            source.SelectedIndex = 0;
            var fixedSource = UiTestActions.Find<ComboBox>(window, "ValueSource_1");
            Assert.Equal(left, fixedSource.TranslatePoint(default, window)!.Value.X);
            foreach (var axis in new[] { "X", "Y" })
            {
                var input = UiTestActions.Find<TextBox>(window, "DirectValue_1_" + axis);
                Assert.Same(InspectorField(fixedSource), InspectorField(input));
                Assert.Equal("20", input.Text);
            }
            UiTestActions.Find<TextBox>(window, "DirectValue_1_X").Text = "35";
            UiTestActions.Find<TextBox>(window, "DirectValue_1_Y").Text = "75";
            Assert.Equal("at 1 scale factor(vec2(0.35, 0.75))", session.Selected!.Text);
            Assert.True(session.CanRun, session.Status);
            UiTestActions.Find<ComboBox>(window, "ValueSource_1").SelectedIndex = 1;
            Assert.Equal(last.Text, session.Selected.Text);
            UiTestActions.Click(window, "Undo");
            Assert.Equal("at 1 scale factor(vec2(0.35, 0.75))", session.Selected.Text);
            UiTestActions.Click(window, "Redo");
            Assert.Equal(last.Text, session.Selected.Text);

            UiTestActions.Click(window, "FormulaToggle_1");
            UiTestActions.Click(window, "FormulaTextMode");
            var formula = UiTestActions.Find<TextBox>(window, "FormulaInput");
            Assert.Same(InspectorField(formula), InspectorField(UiTestActions.Find<ToolbarToggleButton>(window, "FormulaToggle_1")));
            formula.Text = "scale * 2";
            Assert.Equal("at 1 scale factor(scale * 2)", session.Selected.Text);
            UiTestActions.Click(window, "FormulaToggle_1");
            Assert.Equal(session.Selected.Text, UiTestActions.Find<TextBox>(window, "BlockText").Text);
            UiTestActions.Click(window, "FormulaToggle_1");
            UiTestActions.Click(window, "FormulaTextMode");
            Assert.Equal("scale * 2", UiTestActions.Find<TextBox>(window, "FormulaInput").Text);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaFact]
    public async Task UnfinishedPercentRecoversInDisplayUnitsAndDoesNotOverwriteAnotherSlot()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var context = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await context.Initialization;
        var window = new EffectDesignerWindow(context, null, BuiltinEffectScripts.Get("pop-out").Source);
        try
        {
            window.Show();
            var session = window.Session;
            var last = session.Document.Nodes.Walk().Last(n => n.Kind == "at");
            window.Editor.OpenDocument(session.Document with { SelectedId = last.Id });
            var progress = UiTestActions.Find<TextBox>(window, "DirectValue_0");
            progress.Text = "75";
            var interpolation = InspectorField(UiTestActions.Find<ComboBox>(window, "FormulaInterpolation"));
            Assert.True(interpolation.IsVisible);
            Assert.NotSame(InspectorField(progress), interpolation);
            Assert.Equal("at 0.75 scale factor(scale)", session.Selected!.Text);
            var active = session.Selected;
            var precise = active with { Text = "at 0.750 scale factor(scale)" };
            session.ChangeNode(precise);
            window.Editor.OpenDocument(session.Document);
            UiTestActions.Find<TextBox>(window, "DirectValue_0").Text = "-";
            Assert.False(session.CanRun);
            Assert.False(UiTestActions.Find<ComboBox>(window, "ValueSource_1").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<TextBox>(window, "BlockText").IsEffectivelyEnabled);

            var unfinished = session.Document;
            foreach (var language in new[] { "zh-CN", "ja-JP", "en-US" })
            {
                Localization.SetLanguage(language);
                Assert.Equal("-", UiTestActions.Find<TextBox>(window, "DirectValue_0").Text);
                var source = UiTestActions.Find<ComboBox>(window, "ValueSource_1");
                Assert.Equal(Localization.Get("EffectDesigner.Parameter") + " · scale", source.SelectedItem);
                Assert.Same(unfinished, session.Document);
            }

            var locate = window.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Localization.Get("EffectDesigner.Locate")));
            UiTestActions.Click(window, locate);
            var recovered = UiTestActions.Find<TextBox>(window, "DirectValue_0");
            Assert.Equal("-", recovered.Text);
            Assert.True(recovered.Focus());
            UiTestActions.Press(window, Key.Escape);
            Assert.Equal("75", recovered.Text);
            Assert.Equal(precise.Text, session.Selected!.Text);
            Assert.True(session.CanRun, session.Status);
            Assert.True(UiTestActions.Find<ComboBox>(window, "ValueSource_1").IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
