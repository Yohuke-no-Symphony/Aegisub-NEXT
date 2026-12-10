using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

internal sealed class SpeechModelUninstallDialog : Window
{
    private readonly List<IDisposable> localizationBindings = [];

    internal SpeechModelUninstallDialog(string modelName, string titleKey = "Settings.McpSpeechUninstallTitle",
        string promptKey = "Settings.McpSpeechUninstallPrompt")
    {
        Width = 470;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("business-surface");

        var message = new TextBlock { Name = "SpeechUninstallMessage", TextWrapping = TextWrapping.Wrap };
        var cancel = new Button { Name = "SpeechCancelUninstall", IsCancel = true, IsDefault = true };
        var uninstall = new Button { Name = "SpeechConfirmUninstall" };
        localizationBindings.Add(this.Bind(TitleProperty, Localization.Observe(titleKey).ToBinding()));
        localizationBindings.Add(message.Bind(TextBlock.TextProperty,
            Localization.Observe(() => Localization.Format(promptKey, modelName)).ToBinding()));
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
