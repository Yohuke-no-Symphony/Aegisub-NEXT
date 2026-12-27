using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectDesigner;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class FormulaEditorUiTests
{
    [AvaloniaFact]
    public void ConditionBlocksAndFormulaShareOnlyValidEditsAndEscapeRestoresTheLastExpression()
    {
        using var environment = new UiTestEnvironment();
        var changes = new List<string>();
        string? draft = null;
        var symbols = new Dictionary<string, EffectScriptParameterKind>
        {
            ["effect.duration"] = EffectScriptParameterKind.DURATION,
            ["duration"] = EffectScriptParameterKind.DURATION
        };
        var editor = new FormulaEditor("effect.duration < 2 * duration", changes.Add, text =>
        {
            EffectScriptFormula.Validate(text, symbols, EffectScriptParameterKind.BOOLEAN);
            return null;
        }, text => draft = text);
        var window = new Window { Width = 360, Height = 490, Content = editor };
        try
        {
            window.Show();
            Flush(window);
            Assert.Empty(changes);
            UiTestActions.Find<ComboBox>(window, "FormulaOperator_").SelectedItem = "<=";
            Assert.Equal("effect.duration <= 2 * duration", Assert.Single(changes));
            UiTestActions.Click(window, "FormulaTextMode");
            var input = UiTestActions.Find<TextBox>(window, "FormulaInput");
            Assert.Equal(changes[0], input.Text);
            Assert.True(input.Focus());
            input.Text = "effect.duration <= 2";
            Assert.Equal(input.Text, draft);
            Assert.Single(changes);
            input.Text = "effect.duration <";
            Assert.True(UiTestActions.Find<TextBlock>(window, "FormulaError").IsVisible);
            UiTestActions.Press(window, Key.Escape);
            Assert.Equal(changes[0], input.Text);
            Assert.Null(draft);
            input.Text = "effect.duration < (duration + 1ms) * 2";
            UiTestActions.Click(window, "FormulaBlocks");
            Assert.Equal("1ms", UiTestActions.Find<TextBox>(window, "FormulaTerm_1_0_1").Text);
            Assert.Equal(2, changes.Count);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DragReplacesOneOperandAndCancelledDragLeavesTheOtherTermUntouched()
    {
        using var environment = new UiTestEnvironment();
        var changes = new List<string>();
        var editor = new FormulaEditor("a - (b - c)", changes.Add);
        var window = new Window { Width = 330, Height = 420, Content = editor };
        try
        {
            window.Show();
            Flush(window);
            var source = UiTestActions.Find<Border>(window, "FormulaRow_0");
            var target = UiTestActions.Find<Border>(window, "FormulaRow_1_1");
            var begin = source.TranslatePoint(new(9, source.Bounds.Height / 2), window)!.Value;
            var end = target.TranslatePoint(new(20, target.Bounds.Height / 2), window)!.Value;
            window.MouseDown(begin, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(new Point(-10, -10), MouseButton.Left);
            Assert.Empty(changes);
            window.MouseDown(begin, MouseButton.Left);
            window.MouseMove(end);
            window.MouseUp(end, MouseButton.Left);
            Flush(window);
            Assert.Equal("a - (b - a)", Assert.Single(changes));
            Assert.Equal("a", UiTestActions.Find<TextBox>(window, "FormulaTerm_1_1").Text);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Flush(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
