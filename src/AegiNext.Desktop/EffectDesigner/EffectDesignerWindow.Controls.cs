using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AegiNext.Desktop.EffectLibrary.Effects;
using Avalonia.VisualTree;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Styling;
using Avalonia.Controls.Templates;
using Avalonia.Automation;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private static Button ActionButton(string label, Action run)
    {
        var button = new Button { Content = label, Classes = { "designer" } };
        button.Click += (_, _) => run();
        return button;
    }

    private static TextBlock Heading(string label) => new()
    {
        Text = label, Classes = { "field" }, Margin = new Thickness(0, 6, 0, 1), TextWrapping = TextWrapping.Wrap
    };

    private void Palette()
    {
        var panel = Part<StackPanel>("Palette");
        var query = Part<TextBox>("Search").Text?.Trim() ?? "";
        panel.Children.Clear();
        Populate("Actions", BlockPalette.Actions);
        Populate("Logic", BlockPalette.Logic);
        AddLibraryControls(panel, query);

        void Populate(string header, IEnumerable<string> kinds)
        {
            var count = 0;
            foreach (var kind in kinds)
            {
                var label = BlockPalette.Label(kind);
                if (!label.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                    !kind.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (count++ == 0)
                {
                    panel.Children.Add(Heading(L(header)));
                }
                var tile = Tile(label, BlockCanvas.Hue(kind), () => BlockPalette.Create(kind, Work.Nodes), kind);
                tile.Name = "Add_" + kind;
                panel.Children.Add(tile);
            }
        }
    }

    private Button Tile(string label, Color color, Func<EffectDesignNode> factory, string kind = "group")
    {
        var button = ActionButton(label, () => Place(factory()));
        button.Classes.Add("tile");
        button.ContentTemplate = new FuncDataTemplate<string>((text, _) =>
            new IconText { Text = text ?? "", IconKey = "EffectBlock." + kind });
        AutomationProperties.SetName(button, label);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.BorderThickness = new(5, 0, 0, 0);
        button.BorderBrush = new SolidColorBrush(color);
        ToolTip.SetTip(button, label);
        EffectDesignNode? held = null;
        var start = default(Point);
        IPointer? pressed = null;
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
            {
                start = e.GetPosition(canvas);
                e.Pointer.Capture(button);
                pressed = e.Pointer;
            }
        }, RoutingStrategies.Tunnel);
        button.AddHandler(PointerMovedEvent, (_, e) =>
        {
            var point = e.GetPosition(canvas);
            if (pressed == e.Pointer && e.Pointer.Captured == button &&
                (held != null || ((Vector)(point - start)).Length > 5))
            {
                held ??= factory();
                canvas.PreviewDrop(point, held);
            }
        }, RoutingStrategies.Tunnel);
        button.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            pressed = null;
            if (held != null)
            {
                var item = held;
                held = null;
                var point = e.GetPosition(canvas);
                e.Handled = true;
                e.Pointer.Capture(null);
                canvas.CompleteDrop(point, item);
            }
        }, RoutingStrategies.Tunnel);
        button.PointerCaptureLost += (_, _) =>
        {
            pressed = null;
            if (held != null)
            {
                held = null;
                canvas.Cancel();
            }
        };
        return button;
    }

    private void AddHere(DesignSlot slot)
    {
        var menu = CreateInsertMenu(slot);
        if (menu.Items.Count > 0)
        {
            menu.Open(canvas);
        }
    }

    internal ContextMenu CreateInsertMenu(DesignSlot slot)
    {
        var menu = new ContextMenu();
        foreach (var kind in BlockPalette.Actions.Concat(BlockPalette.Logic))
        {
            var block = BlockPalette.Create(kind, Work.Nodes);
            if (Work.Nodes.Fits(slot, block))
            {
                var command = new MenuItem
                {
                    Header = BlockPalette.Label(kind),
                    Icon = WorkbenchIcon.Create("EffectBlock." + kind)
                };
                command.Click += (_, _) => Place(block, slot);
                menu.Items.Add(command);
            }
        }
        return menu;
    }

    private void Inspector()
    {
        var panel = Part<StackPanel>("Inspector");
        panel.Children.Clear();
        var row = new WrapPanel();
        panel.Children.Add(row);
        if (Session.Selected is not { } node)
        {
            panel.Children.Add(Heading(L("Select")));
            return;
        }
        row.Children.Add(new TextBlock
        {
            Text = BlockPalette.Label(node.Kind), Classes = { "heading" },
            VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0)
        });
        if (node.IsContainer() && node.Id != Root)
        {
            row.Children.Add(ActionButton(L("Child"), () => Enter(node.Id)));
        }
        if (node.Kind is not ("effect" or "short-clip"))
        {
            row.Children.Add(ActionButton(L("Delete"), Delete));
        }
        var line = new TextBox { Name = "BlockText", Text = node.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
        line.TextChanged += (_, _) =>
        {
            if (updating || !line.IsAttachedToVisualTree() || Session.Selected is not { } active || active.Id != node.Id ||
                active.Text == line.Text)
            {
                return;
            }
            Session.ChangeNode(active with { Text = line.Text ?? "" }, "line-" + node.Id);
        };
        line.LostFocus += (_, _) =>
        {
            Session.EndInput();
            if (line.Text != node.Text && !updating && !closed)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!closed && line.IsAttachedToVisualTree() && Session.Selected?.Id == node.Id)
                    {
                        Inspector();
                    }
                });
            }
        };
        line.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Enter)
            {
                if (e.Key == Key.Escape && Session.Selected is { } active)
                {
                    Session.ChangeNode(active with { Text = node.Text }, "line-" + node.Id);
                }
                canvas.Focus();
                Refresh();
                e.Handled = true;
            }
        };
        AddVersionControls(node, panel);
        AddFormulaControls(node, panel);
        panel.Children.Add(Heading(node.Kind == "group" ? L("BlockName") : L("Directive")));
        panel.Children.Add(line);
    }

    private Window Dialog(string title, Control content, int width = 460, int height = 540)
    {
        var window = new Window
        {
            Title = title, Width = width, Height = height, MinWidth = 350, MinHeight = 250,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Classes = { "business-surface" },
            Content = new ScrollViewer
            {
                Content = new Border { Padding = new Thickness(16), Child = content },
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            }
        };
        return window;
    }

    private async void OpenWorks(object? sender, RoutedEventArgs e)
    {
        await Guard(async () =>
        {
            if (!await Session.FlushAsync())
            {
                return;
            }
            var list = new StackPanel { Spacing = 6 };
            var dialog = Dialog(L("Works"), list);
            var choices = await Session.Store.ListAsync();
            void Add(string label, Func<Task<EffectDesignDocument>> open)
            {
                var button = ActionButton(label, () => dialog.Close(open));
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                list.Children.Add(button);
            }
            Add("+  " + L("New"), () => Task.FromResult(EffectDesignerSession.NewWork()));
            list.Children.Add(Heading(L("Works")));
            foreach (var work in choices)
            {
                Add(work.Name, () => Session.Store.LoadAsync(work.WorkId));
            }
            foreach (var damaged in await Session.Store.ListDamagedAsync())
            {
                Add(L("RestoreCopy") + " · " + damaged.ToString("N")[..8], () => Session.Store.RecoverCopyAsync(damaged));
            }
            list.Children.Add(Heading(L("Examples")));
            foreach (var template in BuiltinEffectScripts.Templates)
            {
                var label = Localization.Get(EffectScriptLibraryItem.BuiltinNameKey(template.Script.Id));
                Add(label, () => Task.FromResult(EffectDesignerSession.NewWork(template.Source, label)));
            }
            var load = await dialog.ShowDialog<Func<Task<EffectDesignDocument>>?>(this);
            if (load != null)
            {
                OpenDocument(await load());
            }
        });
    }

    internal void OpenDocument(EffectDesignDocument work)
    {
        path.Clear();
        Session.Open(work);
        canvas.Center();
        Palette();
        Refresh();
    }
}
