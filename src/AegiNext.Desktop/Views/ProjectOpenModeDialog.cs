using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AegiNext.Desktop.Views;

internal sealed class ProjectOpenModeDialog : Window
{
    private readonly List<IDisposable> bindings = [];

    internal ProjectOpenModeDialog()
    {
        bindings.Add(this.Bind(TitleProperty, Localization.Observe("Workbench.OpenProject").ToBinding()));
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(20),
            Spacing = 8,
            Children =
            {
                AddButton("Cancel", ProjectOpenMode.CANCEL),
                AddButton("OpenProjectInNewWindow", ProjectOpenMode.NEW),
                AddButton("OpenProjectInCurrentWindow", ProjectOpenMode.CURRENT)
            }
        };
        Closed += OnClosed;
    }

    private Button AddButton(string key, ProjectOpenMode mode)
    {
        var button = new Button
        {
            Name = key + "Button",
            IsDefault = mode == ProjectOpenMode.CURRENT,
            IsCancel = mode == ProjectOpenMode.CANCEL,
            Padding = new Thickness(14, 7)
        };
        bindings.Add(button.Bind(ContentControl.ContentProperty, Localization.Observe("Workbench." + key).ToBinding()));
        button.Click += (_, _) => Close(mode);
        return button;
    }

    private void OnClosed(object? sender, EventArgs args)
    {
        Closed -= OnClosed;
        foreach (var binding in bindings)
        {
            binding.Dispose();
        }
        bindings.Clear();
    }
}
