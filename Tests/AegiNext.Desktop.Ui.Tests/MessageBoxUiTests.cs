using System.Globalization;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.MessageBox;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class MessageBoxUiTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StringValidationKeepsRejectedTextEditableAndReturnsTheValidatedValue(bool dark)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window { RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light };
        owner.Show();
        var answer = ShowMessageBox.InputString(new()
        {
            Owner = owner,
            Value = "reserved",
            Trim = true,
            OnValidation = static text => text == "available"
        });
        var dialog = Assert.Single(owner.OwnedWindows.OfType<InputStringMessageBox>());
        try
        {
            var input = UiTestActions.Find<TextBox>(dialog, "MessageBoxStringInput");
            var error = UiTestActions.Find<TextBlock>(dialog, "MessageBoxValidationError");
            var border = UiTestActions.Find<Border>(dialog, "MessageBoxStringErrorBorder");
            var confirm = UiTestActions.Find<Button>(dialog, "MessageBoxOkButton");
            Assert.True(input.IsFocused);
            Assert.True(error.IsEffectivelyVisible);
            Assert.True(border.IsEffectivelyVisible);
            Assert.NotNull(border.BorderBrush);
            Assert.False(confirm.IsEffectivelyEnabled);
            UiTestActions.Press(dialog, Key.Enter);
            Assert.False(answer.IsCompleted);
            Assert.Equal("reserved", input.Text);

            input.Text = "  available  ";
            Dispatcher.UIThread.RunJobs();
            Assert.False(error.IsEffectivelyVisible);
            Assert.False(border.IsEffectivelyVisible);
            Assert.True(confirm.IsEffectivelyEnabled);
            dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            var result = await answer.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(result.IsConfirmed);
            Assert.Equal("available", result.Value);
        }
        finally
        {
            dialog.CloseIfOpen();
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("Common")]
    [InlineData("Combo")]
    [InlineData("Number")]
    [InlineData("String")]
    public async Task OwnedWindowsUseCenteredEqualButtonsAndHonorExplicitSize(string kind)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        owner.Show();
        const double width = 480;
        const double height = 250;
        Task<MessageBoxAction> answer = kind switch
        {
            "Common" => GetAction(ShowMessageBox.Common(new()
            {
                Owner = owner, Width = width, Height = height, Message = "Body", ShowCancel = true, ShowThird = true,
                OkButtonText = "Save the current changes", ThirdButtonText = "Discard"
            })),
            "Combo" => GetAction(ShowMessageBox.Combo(new ComboMessageBoxArgs<string>
            {
                Owner = owner, Width = width, Height = height, Message = "Body", ComboItems = ["First", "Second"]
            })),
            "Number" => GetAction(ShowMessageBox.InputNumber(new()
            {
                Owner = owner, Width = width, Height = height, Message = "Body", Label = "Value"
            })),
            _ => GetAction(ShowMessageBox.InputString(new()
            {
                Owner = owner, Width = width, Height = height, Message = "Body", Label = "Value"
            }))
        };
        var dialog = Assert.Single(owner.OwnedWindows);
        try
        {
            Assert.True(dialog.CanResize);
            Assert.Equal(SizeToContent.Manual, dialog.SizeToContent);
            Assert.Equal(width, dialog.ClientSize.Width, 1);
            Assert.Equal(height, dialog.ClientSize.Height, 1);
            AssertActionGeometry(dialog, kind == "Common");

            dialog.Width += 48;
            dialog.Height += 50;
            dialog.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(width + 48, dialog.ClientSize.Width, 1);
            Assert.Equal(height + 50, dialog.ClientSize.Height, 1);
            AssertActionGeometry(dialog, kind == "Common");

            UiTestActions.Click(dialog, kind == "Common" ? "MessageBoxThirdButton" : "MessageBoxCancelButton");
            Assert.Equal(kind == "Common" ? MessageBoxAction.THIRD : MessageBoxAction.CANCEL, await answer);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task ExplicitCancellationAndClosingReturnDifferentActions()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        owner.Show();
        try
        {
            var answer = ShowMessageBox.Common(new() { Owner = owner, ShowCancel = true, Message = "Choose an action" });
            var dialog = Assert.Single(owner.OwnedWindows.OfType<CommonMessageBox>());
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.Equal(MessageBoxAction.CANCEL, (await answer).Action);
            owner.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);

            answer = ShowMessageBox.Common(new() { Owner = owner, ShowCancel = true, Message = "Choose an action" });
            dialog = Assert.Single(owner.OwnedWindows.OfType<CommonMessageBox>());
            dialog.Close();
            Assert.Equal(MessageBoxAction.CLOSED, (await answer).Action);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task NoticeOverloadsPresentTheMatchingIconAndOnlyOneAction()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        owner.Show();
        try
        {
            foreach (var (show, iconKind) in new (Func<Task>, MaterialIconKind)[]
            {
                (() => ShowMessageBox.Info(owner, "Info", "Information"), MaterialIconKind.InformationOutline),
                (() => ShowMessageBox.Warn(owner, "Warning", "Warning text"), MaterialIconKind.AlertOutline),
                (() => ShowMessageBox.Error(owner, "Error", "Error text"), MaterialIconKind.AlertCircleOutline)
            })
            {
                var answer = show();
                var dialog = Assert.Single(owner.OwnedWindows.OfType<CommonMessageBox>());
                var glyph = UiTestActions.Find<MaterialIcon>(dialog, "MessageBoxStandardIcon");
                Assert.Equal(iconKind, glyph.Kind);
                Assert.True(glyph.IsEffectivelyVisible);
                var message = UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage");
                Assert.Equal(2 * message.LineHeight, glyph.Bounds.Height);
                Assert.Equal(glyph.Bounds.Height, glyph.Bounds.Width);
                Assert.False(UiTestActions.Find<Button>(dialog, "MessageBoxCancelButton").IsEffectivelyVisible);
                Assert.False(UiTestActions.Find<Button>(dialog, "MessageBoxThirdButton").IsEffectivelyVisible);
                UiTestActions.Click(dialog, "MessageBoxOkButton");
                await answer;
            }
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task ComboUsesTheSelectedIndexToReturnTheOriginalOption()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        owner.Show();
        var first = new object();
        var second = new object();
        var answer = ShowMessageBox.Combo(new ComboMessageBoxArgs<object>
        {
            Owner = owner, Title = "Choose", ComboItems = [first, second], DefaultIndex = 1, ItemText = _ => "Same label"
        });
        var dialog = Assert.Single(owner.OwnedWindows.OfType<ComboMessageBox>());
        try
        {
            Assert.Equal(SizeToContent.WidthAndHeight, dialog.SizeToContent);
            var combo = UiTestActions.Find<ComboBox>(dialog, "MessageBoxComboInput");
            Assert.Equal(1, combo.SelectedIndex);
            Assert.Equal(new[] { "Same label", "Same label" }, combo.Items.Cast<string>());
            combo.SelectedIndex = 0;
            UiTestActions.Click(dialog, "MessageBoxOkButton");

            var result = await answer;
            Assert.True(result.IsConfirmed);
            Assert.Same(first, result.SelectedItem);
            Assert.Equal(0, result.SelectedIndex);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task DecimalInputPreservesTheDraftAndReturnsAFiniteDouble()
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        owner.Show();
        var answer = ShowMessageBox.InputNumber(new()
        {
            Owner = owner, ShowUpDown = true, Minimum = -10, Maximum = 10, Value = 1.5
        });
        var dialog = Assert.Single(owner.OwnedWindows.OfType<InputNumberMessageBox>());
        try
        {
            var input = UiTestActions.Find<NumericDraftInput>(dialog, "MessageBoxNumberInput");
            Assert.Equal(1.5.ToString(CultureInfo.CurrentCulture), input.RawText);
            var increase = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "+"));
            UiTestActions.Click(dialog, increase);
            Assert.Equal(2.5.ToString(CultureInfo.CurrentCulture), input.RawText);
            input.RawText = "NaN";
            Assert.False(UiTestActions.Find<Button>(dialog, "MessageBoxOkButton").IsEffectivelyEnabled);
            Assert.False(answer.IsCompleted);
            Assert.Equal("NaN", input.RawText);
            var value = -0.01234567890123457;
            input.RawText = value.ToString("R", CultureInfo.CurrentCulture);
            UiTestActions.Click(dialog, "MessageBoxOkButton");

            var result = await answer;
            Assert.True(result.IsConfirmed);
            Assert.Equal(value, result.Value);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultilineAndCodeModesKeepEnterForEditingAndReturnTheUntrimmedText(bool code)
    {
        using var environment = new UiTestEnvironment();
        var owner = new Window();
        owner.Show();
        var answer = ShowMessageBox.InputString(new()
        {
            Owner = owner, UseTextArea = !code, UseCodeEditor = code, Value = "original"
        });
        var dialog = Assert.Single(owner.OwnedWindows.OfType<InputStringMessageBox>());
        try
        {
            var input = UiTestActions.Find<TextBox>(dialog, "MessageBoxStringInput");
            Assert.True(input.AcceptsReturn);
            Assert.Equal(code, input.Classes.Contains("code-input"));
            var lineNumbers = UiTestActions.Find<ScriptLineNumberMargin>(dialog, "MessageBoxCodeLineNumbers");
            Assert.Equal(code, lineNumbers.IsVisible);
            if (code)
            {
                Assert.True(lineNumbers.Bounds.Width > 0);
                Assert.True(input.AcceptsTab);
            }
            input.Focus();
            UiTestActions.SetText(input, "  中文 code  ");
            input.CaretIndex = input.Text!.Length;
            UiTestActions.Press(dialog, Key.Enter);
            Assert.False(answer.IsCompleted);
            Assert.StartsWith("  中文 code  ", input.Text, StringComparison.Ordinal);
            Assert.EndsWith("\n", input.Text, StringComparison.Ordinal);
            UiTestActions.Click(dialog, "MessageBoxOkButton");

            var result = await answer;
            Assert.True(result.IsConfirmed);
            Assert.Equal(input.Text, result.Value);
        }
        finally
        {
            dialog.Close();
            owner.Close();
        }
    }

    private static async Task<MessageBoxAction> GetAction<TResult>(Task<TResult> answer) where TResult : MessageBoxResult
    {
        return (await answer).Action;
    }

    private static void AssertActionGeometry(Window dialog, bool showThird)
    {
        var names = showThird
            ? new[] { "MessageBoxOkButton", "MessageBoxCancelButton", "MessageBoxThirdButton" }
            : ["MessageBoxOkButton", "MessageBoxCancelButton"];
        var buttons = names.Select(name => UiTestActions.Find<Button>(dialog, name)).ToArray();
        var origins = buttons.Select(button => button.TranslatePoint(default, dialog)!.Value).ToArray();
        Assert.All(buttons, button =>
        {
            Assert.True(button.IsEffectivelyVisible);
            Assert.Equal(buttons[0].Bounds.Width, button.Bounds.Width, 1);
            Assert.Equal(buttons[0].Bounds.Height, button.Bounds.Height, 1);
        });
        Assert.All(origins, point => Assert.Equal(origins[0].Y, point.Y, 1));
        var left = origins.Min(point => point.X);
        var right = origins.Max(point => point.X) + buttons[0].Bounds.Width;
        Assert.InRange(Math.Abs(dialog.ClientSize.Width / 2 - (left + right) / 2), 0, 1);
        Assert.InRange(origins[0].Y + buttons[0].Bounds.Height, dialog.ClientSize.Height / 2, dialog.ClientSize.Height);
    }
}
