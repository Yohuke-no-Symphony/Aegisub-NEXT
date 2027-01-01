using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Desktop.Editing;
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
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.Styling;
using Avalonia.Controls.Templates;
using Avalonia.Automation;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private static Button ActionButton(string label, Action run, string? icon = null)
    {
        var button = new Button
        {
            Classes = { "designer" },
            Content = icon == null ? label : new IconText { IconKey = icon, Text = label }
        };
        if (icon != null)
        {
            AutomationProperties.SetName(button, label);
        }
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
            new IconText { Text = text, IconKey = "EffectBlock." + kind });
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
            if (ReferenceEquals(pressed, e.Pointer) && ReferenceEquals(e.Pointer.Captured, button) &&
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

    private void RenameClick(object? sender, RoutedEventArgs e) => Rename();

    internal void Rename() => _ = Guard(RenameWorkAsync);

    private async Task RenameWorkAsync()
    {
        FinishInput();
        var document = Work;
        var result = await ShowMessageBox.InputString(new()
        {
            Owner = HostWindow,
            TitleProvider = () => L("Rename"),
            LabelProvider = () => L("WorkName"),
            Value = document.Name,
            MaxLength = LibraryEntryName.MAX_LENGTH,
            RejectBlank = true,
            RejectControlCharacters = true,
            Trim = true,
            OnValidation = value => LibraryEntryName.IsAvailable(value, scriptEditor != null
                ? scriptEditor.Effects.Where(item => item.Id != document.WorkId).Select(item => item.Name)
                : context.EffectLibrary.Snapshot.Effects.Presets.Where(item => item.Id != document.WorkId).Select(item => item.Name)),
            ValidationErrorKey = "Settings.LibraryNameInvalid"
        });
        if (closed || Work.WorkId != document.WorkId || Work.Name != document.Name ||
            result.Value is not { } name || name == document.Name)
        {
            return;
        }
        Session.Edit(Work with { Name = name });
        Refresh();
    }

    private static Button InspectorAction(string name, string label, string icon, Action run)
    {
        var button = new Button
        {
            Name = name, Classes = { "icon-button", "inspector-action" },
            Content = new IconText { IconKey = icon, Text = label, ShowText = false }
        };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private void Inspector()
    {
        var panel = Part<StackPanel>("Inspector");
        previewValuesChanged = null;
        directiveInput = null;
        panel.Children.Clear();
        if (Session.Selected is not { } node)
        {
            panel.Children.Add(Heading(L("Select")));
            return;
        }
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        panel.Children.Add(row);
        row.Children.Add(new TextBlock
        {
            Text = InspectorTitle(node), Classes = { "heading" },
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        Grid.SetColumn(actions, 1);
        row.Children.Add(actions);
        if (node.IsContainer() && node.Id != Root)
        {
            actions.Children.Add(InspectorAction("ChildCanvas", L("Child"), "ChildCanvas", () => Enter(node.Id)));
        }
        if (node.Kind is not ("effect" or "short-clip"))
        {
            actions.Children.Add(InspectorAction("DeleteBlock", L("Delete"), "Delete", Delete));
        }
        var line = new TextBox { Name = "BlockText", Text = node.Text, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
        directiveInput = line;
        line.IsEnabled = !Work.Drafts.ContainsKey(node.Id);
        var original = node.Text;
        line.GotFocus += (_, _) => original = line.Text ?? "";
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
            if (line.Text != original && !updating && !closed)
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
                    Session.ChangeNode(active with { Text = original }, "line-" + node.Id);
                }
                canvas.Focus();
                Refresh();
                e.Handled = true;
            }
        };
        var properties = new StackPanel { Spacing = 4 };
        AddBlockInputs(node, properties);
        AddFormulaControls(node, properties);
        if (node.Kind == "group")
        {
            properties.Children.Add(InspectorField(ValueRow(L("BlockName"), line)));
        }
        if (properties.Children.Count > 0)
        {
            panel.Children.Add(properties);
        }
        if (node.Kind != "group")
        {
            panel.Children.Add(new PropertySection
            {
                Name = "ScriptDirective", Header = L("Directive"), Content = line,
                IsExpanded = Session.Problem == node.Id && !Work.Drafts.ContainsKey(node.Id)
            });
        }
    }

    private static Border InspectorField(Control content, Control? detail = null) => new()
    {
        Classes = { "inspector-group" },
        Child = detail == null ? content : new StackPanel { Spacing = 4, Children = { content, detail } }
    };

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
            FinishInput();
            await Session.FlushAsync();
            await context.RunEffectOperationAsync(() => context.EffectLibrary.RefreshAsync(), reportError: false);
            var list = new StackPanel { Spacing = 6 };
            var dialog = Dialog(L("Works"), list);
            void Add(string label, Func<EffectDesignDocument> open, string? icon = null)
            {
                var button = ActionButton(label, () => dialog.Close(open), icon);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                list.Children.Add(button);
            }
            void Populate(object? _, EventArgs __)
            {
                list.Children.Clear();
                Add(L("New"), () => Session.AsPersonalCopy(EffectDesignerSession.NewWork()), "Add");
                var presets = context.EffectLibrary.Snapshot.Effects.Presets;
                if (!presets.IsEmpty)
                {
                    list.Children.Add(Heading(Localization.Get("EffectLibrary.MyScripts")));
                    foreach (var item in presets)
                    {
                        Add(item.Name, () =>
                        {
                            var latest = context.EffectLibrary.Snapshot.Effects.Presets.FirstOrDefault(p => p.Id == item.Id)
                                ?? throw new InvalidOperationException(L("Deleted"));
                            return EffectDesignerSession.FromPreset(latest);
                        });
                    }
                }
                list.Children.Add(Heading(Localization.Get("EffectLibrary.BuiltIn")));
                foreach (var template in BuiltinEffectScripts.Templates)
                {
                    var label = Localization.Get(EffectScriptLibraryItem.BuiltinNameKey(template.Script.Id));
                    Add(label, () => Session.AsPersonalCopy(EffectDesignerSession.NewWork(template.Source, label)));
                }
            }

            Populate(null, EventArgs.Empty);
            context.EffectsChanged += Populate;
            try
            {
                var load = await dialog.ShowDialog<Func<EffectDesignDocument>?>(HostWindow);
                if (load == null || (Session.Dirty && !await ConfirmDiscardAsync()))
                {
                    return;
                }
                var work = load();
                var preset = context.EffectLibrary.Snapshot.Effects.Presets.FirstOrDefault(item => item.Id == work.WorkId);
                OpenDocument(work, preset);
            }
            finally
            {
                context.EffectsChanged -= Populate;
            }
        });
    }

    internal void OpenDocument(EffectDesignDocument work, EffectScriptPreset? preset = null)
    {
        path.Clear();
        Session.Open(work, preset);
        canvas.Center();
        Palette();
        Refresh();
    }
}
