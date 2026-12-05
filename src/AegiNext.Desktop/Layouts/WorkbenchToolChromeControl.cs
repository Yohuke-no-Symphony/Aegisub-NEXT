using AegiNext.Desktop.Styling;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Dock.Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Settings;

namespace AegiNext.Desktop.Layouts;

internal sealed class WorkbenchToolChromeControl : ToolChromeControl
{
    protected override Type StyleKeyOverride => typeof(ToolChromeControl);

    /// <inheritdoc />
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        foreach (var name in new[] { "PART_MenuButton", "PART_PinButton", "PART_MaximizeRestoreButton", "PART_CloseButton" })
        {
            if (e.NameScope.Find<Button>(name) is { } button)
            {
                button.Classes.Add("dock-chrome");
            }
        }

        if (e.NameScope.Find<Button>("PART_MenuButton") is { Parent: StackPanel actions } menuButton &&
            e.NameScope.Find<TextBlock>("PART_Title") is { } title)
        {
            var info = new Button
            {
                Name = "VideoInfoTitleButton",
                Classes = { "dock-chrome", "video-info-title" },
                Content = WorkbenchIcon.Create("VIEW_VIDEO_INFO", 14),
                [!Button.CommandProperty] = new Binding($"{nameof(IToolDock.ActiveDockable)}.{nameof(WorkbenchDockPanel.ShowVideoInfoCommand)}"),
                [!ThemeProperty] = menuButton[!ThemeProperty],
                [!ForegroundProperty] = title[!TextBlock.ForegroundProperty]
            };
            info[!IsVisibleProperty] = new Binding(nameof(Button.Command)) { Source = info, Converter = ObjectConverters.IsNotNull };
            DockProperties.SetIsDragEnabled(info, false);
            actions.Children.Insert(actions.Children.IndexOf(menuButton), info);
        }
    }
}
