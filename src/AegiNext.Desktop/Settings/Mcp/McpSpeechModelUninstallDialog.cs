using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AegiNext.Desktop.Settings.Mcp;

internal sealed class McpSpeechModelUninstallDialog : Window
{
    private readonly List<IDisposable> localizationBindings = [];

    internal McpSpeechModelUninstallDialog(string modelName)
    {
        Width = 470;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("business-surface");

        var message = new TextBlock { Name = "McpSpeechUninstallMessage", TextWrapping = TextWrapping.Wrap };
        var cancel = new Button { Name = "McpSpeechCancelUninstall", IsCancel = true, IsDefault = true };
        var uninstall = new Button { Name = "McpSpeechConfirmUninstall" };
        localizationBindings.Add(this.Bind(TitleProperty, Localization.Observe("Settings.McpSpeechUninstallTitle").ToBinding()));
        localizationBindings.Add(message.Bind(TextBlock.TextProperty,
            Localization.Observe(() => Localization.Format("Settings.McpSpeechUninstallPrompt", modelName)).ToBinding()));
        localizationBindings.Add(cancel.Bind(ContentControl.ContentProperty, Localization.Observe("Workbench.Cancel").ToBinding()));
        localizationBindings.Add(uninstall.Bind(ContentControl.ContentProperty, Localization.Observe("Settings.McpSpeechUninstall").ToBinding()));
        cancel.Click += (_, _) => Close(false);
        uninstall.Click += (_, _) => Close(true);
        Opened += (_, _) => cancel.Focus();
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 16,
            Children =
            {
                message,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8, Children = { cancel, uninstall }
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
