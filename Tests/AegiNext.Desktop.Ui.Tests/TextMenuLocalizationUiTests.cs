using AegiNext.Desktop.I18n;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>验证 Fluent 文本控件的菜单在显示期间跟随工作台语言。</summary>
public sealed class TextMenuLocalizationUiTests
{
    /// <summary>切换语言会更新现有弹层的标签，并保留文本控件的命令、快捷键和选区。</summary>
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void OpenTextFlyoutUpdatesLabelsWithoutRecreatingActions(bool selectable, bool readOnly)
    {
        var previous = Localization.SelectedLanguageID;
        Control editor = selectable
            ? new SelectableTextBlock { Text = "Selected text" }
            : new TextBox { Text = "Selected text", IsReadOnly = readOnly };
        var window = new Window { Content = editor, Width = 300, Height = 100 };
        try
        {
            Localization.SetLanguage("en-US");
            window.Show();
            window.UpdateLayout();
            if (editor is TextBox input)
            {
                input.SelectAll();
            }
            else
            {
                ((SelectableTextBlock)editor).SelectAll();
            }

            var flyout = Assert.IsType<MenuFlyout>(editor.ContextFlyout);
            flyout.ShowAt(editor);
            Dispatcher.UIThread.RunJobs();
            var items = flyout.Items.OfType<MenuItem>().ToArray();
            var commands = items.Select(item => item.Command).ToArray();
            var gestures = items.Select(item => item.InputGesture).ToArray();
            var enabled = items.Select(item => item.IsEffectivelyEnabled).ToArray();
            Assert.All(items, item => Assert.Contains(item.GetVisualAncestors(), control => control is MenuFlyoutPresenter));
            Assert.All(commands, Assert.NotNull);
            Assert.Equal(selectable ? [TextBox.CopyGesture] : new[] { TextBox.CutGesture, TextBox.CopyGesture, TextBox.PasteGesture }, gestures);
            if (!selectable)
            {
                Assert.Equal(!readOnly, enabled[0]);
            }

            foreach (var language in new[] { "en-US", "zh-CN", "ja-JP" })
            {
                Localization.SetLanguage(language);
                Dispatcher.UIThread.RunJobs();
                var expected = language switch
                {
                    "zh-CN" => new[] { "剪切", "复制", "粘贴" },
                    "ja-JP" => ["切り取り", "コピー", "貼り付け"],
                    _ => ["Cut", "Copy", "Paste"]
                };
                Assert.True(flyout.IsOpen);
                Assert.Equal(selectable ? [expected[1]] : expected, items.Select(item => Assert.IsType<string>(item.Header)));
                Assert.Equal(commands, items.Select(item => item.Command));
                Assert.Equal(gestures, items.Select(item => item.InputGesture));
                Assert.Equal(enabled, items.Select(item => item.IsEffectivelyEnabled));
            }
        }
        finally
        {
            editor.ContextFlyout?.Hide();
            window.Close();
            Localization.SetLanguage(previous);
        }
    }
}
