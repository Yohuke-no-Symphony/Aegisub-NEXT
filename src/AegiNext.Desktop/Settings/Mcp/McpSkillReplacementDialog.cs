using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AegiNext.Desktop.Settings.Mcp;

internal sealed class McpSkillReplacementDialog : Window
{
    private readonly List<IDisposable> localizationBindings = [];

    internal McpSkillReplacementDialog(string targetPath)
    {
        Width = 470;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("business-surface");

        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var path = new SelectableTextBlock { Name = "McpSkillTargetPath", Text = targetPath, TextWrapping = TextWrapping.Wrap };
        var cancel = new Button { Name = "McpSkillCancelButton", IsCancel = true, IsDefault = true };
        var replace = new Button { Name = "McpSkillReplaceButton" };
        localizationBindings.Add(this.Bind(TitleProperty, Localization.Observe("Settings.McpSkillReplaceTitle").ToBinding()));
        localizationBindings.Add(message.Bind(TextBlock.TextProperty, Localization.Observe("Settings.McpSkillReplacePrompt").ToBinding()));
        localizationBindings.Add(cancel.Bind(ContentControl.ContentProperty, Localization.Observe("Workbench.Cancel").ToBinding()));
        localizationBindings.Add(replace.Bind(ContentControl.ContentProperty, Localization.Observe("Settings.McpSkillReplace").ToBinding()));
        cancel.Click += (_, _) => Close(false);
        replace.Click += (_, _) => Close(true);
        Opened += (_, _) => cancel.Focus();
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                message,
                new ScrollViewer { MaxHeight = 160, Content = path },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, replace }
                }
            }
        };
        Closed += OnClosed;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Closed -= OnClosed;
        foreach (var binding in localizationBindings)
        {
            binding.Dispose();
        }
        localizationBindings.Clear();
    }
}
