using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.Editing;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private ImmutableArray<EffectBlock> displayedBlocks;
    private static readonly string[] colors = ["#9F416F", "#18736D", "#6051AB", "#3062AC", "#AD591C"];

    partial void LoadLibrary()
    {
        if (displayedBlocks != context.EffectLibrary.Snapshot.Blocks)
        {
            Palette();
        }
    }

    partial void AddLibraryControls(StackPanel panel, string query)
    {
        displayedBlocks = context.EffectLibrary.Snapshot.Blocks;
        var first = true;
        foreach (var block in displayedBlocks)
        {
            if (!block.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }
            if (first)
            {
                panel.Children.Add(Heading(L("Mine")));
                first = false;
            }
            var hue = Color.TryParse(block.Color, out var color) ? color : BlockCanvas.Hue("group");
            panel.Children.Add(Tile(block.Name, hue, () => EffectDesignBlocks.Instantiate(block)));
        }
    }

    private static IEnumerable<(BlockPort Port, string? Value)> BlockInputs(EffectDesignNode group)
    {
        if (group.Ports.IsEmpty)
        {
            yield break;
        }
        var targets = group.Children.Walk().ToDictionary(n => n.Id);
        foreach (var port in group.Ports)
        {
            if (!targets.TryGetValue(port.NodeId, out var target))
            {
                yield return (port, null);
                continue;
            }
            var slots = EffectDesignScript.GetExpressions(target.Text);
            yield return (port, (uint)port.Index < (uint)slots.Length ? slots[port.Index].Text : null);
        }
    }

    partial void AddBlockInputs(EffectDesignNode node, StackPanel inspector)
    {
        foreach (var (port, text) in BlockInputs(node))
        {
            if (text == null)
            {
                inspector.Children.Add(Heading(port.Name + " · " + L("MissingBlock")));
                continue;
            }
            inspector.Children.Add(Heading(port.Name));
            var input = new TextBox { Text = text };
            AutomationProperties.SetName(input, port.Name);
            var apply = ActionButton(L("Apply"), () =>
            {
                try
                {
                    if (Session.Selected is { } current && current.Id == node.Id)
                    {
                        var replacement = EffectDesignPorts.Change(current, port, input.Text?.Trim() ?? "");
                        EffectDesignScript.Export(Work.Nodes.Update(node.Id, _ => replacement));
                        Session.ChangeNode(replacement);
                        Refresh();
                    }
                }
                catch (Exception ex)
                {
                    Session.Notify(ex.Message);
                }
            });
            inspector.Children.Add(Pair(input, apply));
        }
    }

    private static Grid Pair(Control left, Control right)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 5 };
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    private async Task WrapAsync()
    {
        if (Session.Selected is not { } selected || selected.Kind is "var" or "effect" or "short-clip" or "elif" ||
            Work.Nodes.Locate(selected.Id) is not { } slot || !Session.CanRun)
        {
            Session.Notify(L("ChooseGroup"));
            return;
        }
        var siblings = Work.Nodes.Branch(slot);
        var count = siblings.Skip(slot.Index).TakeWhile(n => n.Kind is not ("var" or "effect" or "short-clip" or "elif")).Count();
        var form = new StackPanel { Spacing = 7 };
        var dialog = Dialog(L("Wrap"), form, 540, 640);
        var prefix = selected.Kind == "group" ? selected.Text : BlockPalette.Label(selected.Kind);
        var name = new TextBox
        {
            Name = "DefinitionName",
            MaxLength = LibraryEntryName.MAX_LENGTH,
            Text = LibraryEntryName.Suggest(prefix, context.EffectLibrary.Snapshot.Blocks.Select(b => b.Name))
        };
        AutomationProperties.SetName(name, L("BlockName"));
        form.Children.Add(Heading(L("BlockName")));
        form.Children.Add(name);
        var selectedColor = selected.Color.Length == 0 ? colors[0] : selected.Color;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var hex in colors)
        {
            var choice = ActionButton(hex == selectedColor ? "✓" : "", () =>
            {
                selectedColor = hex;
                foreach (var swatch in swatches.Children.OfType<Button>())
                {
                    swatch.Content = (string?)swatch.Tag == hex ? "✓" : "";
                }
            });
            choice.Background = new SolidColorBrush(Color.Parse(hex));
            choice.Foreground = Brushes.White;
            choice.Tag = hex;
            choice.Width = 38;
            swatches.Children.Add(choice);
        }
        form.Children.Add(swatches);
        var range = new ComboBox
        {
            ItemsSource = siblings.Skip(slot.Index).Take(count).Select((n, i) => $"{i + 1} · {n.Text}").ToArray(),
            HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0
        };
        form.Children.Add(Heading(L("WrapThrough")));
        form.Children.Add(range);
        form.Children.Add(Heading(L("Expose")));
        var fields = new StackPanel { Spacing = 5 };
        form.Children.Add(fields);
        var inputs = new List<(CheckBox Use, TextBox Name, TextBox Default, BlockPort Binding)>();
        EffectDesignNode Group()
        {
            if (range.SelectedIndex == 0 && selected.Kind == "group")
            {
                return selected with { Text = name.Text ?? "" };
            }
            return new()
            {
                Kind = "group", Text = name.Text ?? "",
                Children = siblings.Slice(slot.Index, range.SelectedIndex + 1)
            };
        }
        void Fields()
        {
            fields.Children.Clear();
            inputs.Clear();
            var group = Group();
            var bindings = group.Ports.ToDictionary(port => (port.NodeId, port.Index));
            foreach (var n in group.Children.Walk().Where(n => n.Kind != "group"))
            {
                var slots = EffectDesignScript.GetExpressions(n.Text);
                for (var i = 0; i < slots.Length; i++)
                {
                    var part = slots[i];
                    var port = bindings.GetValueOrDefault((n.Id, i));
                    var check = new CheckBox { IsChecked = port != null, Content = n.Text };
                    var title = new TextBox
                    {
                        MaxLength = LibraryEntryName.MAX_LENGTH,
                        Text = port?.Name ?? $"{BlockPalette.Label(n.Kind)} {inputs.Count + 1}"
                    };
                    var value = new TextBox { Width = 164, Text = part.Text };
                    fields.Children.Add(check);
                    fields.Children.Add(Pair(title, value));
                    inputs.Add((check, title, value, port ?? new BlockPort { NodeId = n.Id, Index = i }));
                }
            }
        }
        range.SelectionChanged += (_, _) => Fields();
        Fields();
        var error = Heading("");
        form.Children.Add(error);
        var accept = ActionButton(L("SaveBlock"), () =>
        {
            try
            {
                if (LibraryEntryName.Normalize(name.Text ?? "") is not { } blockName)
                {
                    error.Text = L("BlockName");
                    return;
                }
                var all = inputs.Where(p => p.Use.IsChecked == true).Select(p => p.Binding with
                {
                    Name = p.Name.Text?.Trim() ?? "", DefaultValue = p.Default.Text?.Trim() ?? ""
                }).ToImmutableArray();
                if (all.Any(p => p.Name.Length == 0) || all.DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Count() != all.Length)
                {
                    error.Text = L("Unique");
                    return;
                }
                var group = Group() with { Text = blockName, Color = selectedColor, Ports = all };
                var defaults = EffectDesignPorts.Defaults(group);
                var block = new EffectBlock
                {
                    Name = blockName,
                    Color = selectedColor,
                    Nodes = defaults.Children,
                    Ports = defaults.Ports
                };
                EffectDesignBlocks.Validate(block);
                var replaced = siblings.RemoveRange(slot.Index, range.SelectedIndex + 1).Insert(slot.Index, defaults);
                EffectDesignScript.Export(Work.Nodes.ReplaceBranch(slot, replaced));
                dialog.Close((group, block));
            }
            catch (Exception ex)
            {
                error.Text = ex.Message;
            }
        });
        accept.Name = "ConfirmBlock";
        accept.Classes.Add("accent");
        form.Children.Add(accept);
        var captured = Work.Nodes;
        var result = await dialog.ShowDialog<(EffectDesignNode Group, EffectBlock Block)?>(HostWindow);
        if (result is not { } chosen)
        {
            return;
        }
        var saved = chosen.Block;
        await context.RunEffectOperationAsync(() => context.EffectLibrary.UpdateBlocksAsync(blocks =>
        {
            saved = chosen.Block with { Name = LibraryEntryName.Suggest(chosen.Block.Name, blocks.Select(b => b.Name)) };
            return blocks.Add(saved);
        }), reportError: false);
        if (closed)
        {
            return;
        }
        if (captured == Work.Nodes)
        {
            var group = chosen.Group with { Text = saved.Name };
            var replacement = siblings.RemoveRange(slot.Index, range.SelectedIndex + 1).Insert(slot.Index, group);
            Session.Edit(Work with { Nodes = Work.Nodes.ReplaceBranch(slot, replacement), SelectedId = group.Id });
        }
        Refresh();
        Session.Notify(saved.Name);
    }
}
