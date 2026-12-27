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

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private ImmutableArray<BlockVersion> library = [];
    private static readonly string[] colors = ["#9F416F", "#18736D", "#6051AB", "#3062AC", "#AD591C"];
    private static string VersionLabel(BlockVersion block) =>
        $"{block.Name} · v{block.Version} · {block.BranchId.ToString("N")[..6]}";

    partial void LoadLibrary()
    {
        _ = ReloadLibrary();
    }

    private async Task ReloadLibrary()
    {
        try
        {
            library = await Session.Store.ListVersionsAsync();
            if (!closed)
            {
                Palette();
            }
        }
        catch (Exception ex)
        {
            Session.Notify(ex.Message);
        }
    }

    partial void AddLibraryControls(StackPanel panel, string query)
    {
        panel.Children.Add(Heading(L("Mine")));
        foreach (var version in library.Where(v => v.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
        {
            var tile = ActionButton(VersionLabel(version), () => InsertVersion(version));
            tile.HorizontalAlignment = HorizontalAlignment.Stretch;
            tile.HorizontalContentAlignment = HorizontalAlignment.Left;
            tile.BorderThickness = new(5, 0, 0, 0);
            tile.BorderBrush = new SolidColorBrush(Color.TryParse(version.Color, out var color) ? color : BlockCanvas.Hue("group"));
            ToolTip.SetTip(tile, VersionLabel(version));
            panel.Children.Add(tile);
        }
    }

    private void InsertVersion(BlockVersion definition)
    {
        try
        {
            var (doc, version) = EffectDesignBlocks.Include(Work, definition, library);
            var item = EffectDesignBlocks.Instantiate(version);
            if (Session.FindSlot(item, Root) is not { } slot)
            {
                Session.Notify(L("BadSlot"));
                return;
            }
            var next = doc with { Nodes = doc.Nodes.Place(slot, item), SelectedId = item.Id };
            Session.Edit(next);
            Refresh(true);
        }
        catch (Exception ex)
        {
            Session.Notify(ex.Message);
        }
    }

    partial void AddActions(StackPanel actions, StackPanel canvasActions)
    {
        var wrap = ActionButton(L("Wrap"), () => _ = Guard(() => WrapAsync(false)));
        wrap.Name = "WrapBlocks";
        canvasActions.Children.Add(wrap);
        AddBatchAction(actions);
    }

    partial void AddBatchAction(StackPanel actions);
    partial void AddUpdates(EffectDesignNode node, BlockVersion original, StackPanel panel);

    partial void AddVersionControls(EffectDesignNode node, StackPanel inspector)
    {
        if (!node.VersionId.HasValue)
        {
            return;
        }
        var version = Work.Versions.FirstOrDefault(v => v.VersionId == node.VersionId);
        if (version == null)
        {
            inspector.Children.Add(Heading(L("MissingBlock")));
            return;
        }
        var modified = EffectDesignPorts.IsModified(node, version);
        inspector.Children.Add(Heading(VersionLabel(version) + (modified ? " · " + L("Local") : "")));
        foreach (var port in node.Ports)
        {
            var target = node.Children.Walk().FirstOrDefault(n => n.Id == port.NodeId);
            if (target == null)
            {
                inspector.Children.Add(Heading(port.Name + " · " + L("MissingBlock")));
                continue;
            }
            var slots = EffectDesignScript.GetExpressions(target.Text);
            if ((uint)port.Index >= (uint)slots.Length)
            {
                inspector.Children.Add(Heading(port.Name + " · " + L("MissingBlock")));
                continue;
            }
            var text = slots[port.Index].Text;
            inspector.Children.Add(Heading(port.Name));
            var input = new TextBox { Text = text };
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
        var actions = new WrapPanel();
        inspector.Children.Add(actions);
        if (modified)
        {
            actions.Children.Add(ActionButton(L("Reset"), () =>
            {
                Session.ChangeNode(EffectDesignBlocks.Restore(node, version));
                Refresh();
            }));
        }
        actions.Children.Add(ActionButton(L("NewVersion"), () => _ = Guard(() => WrapAsync(true))));
        actions.Children.Add(ActionButton(L("Independent"), () => _ = Guard(() => WrapAsync(false))));
        if (!library.Any(v => v.VersionId == version.VersionId))
        {
            actions.Children.Add(ActionButton(L("Collect"), () => _ = Guard(async () =>
            {
                await Session.Store.AddVersionAsync(version, Work.Versions);
                await ReloadLibrary();
                Refresh();
            })));
        }
        AddUpdates(node, version, inspector);
    }

    private static Grid Pair(Control left, Control right)
    {
        var row = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 5 };
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    private async Task WrapAsync(bool publishVersion)
    {
        if (Session.Selected is not { } selected || selected.Kind is "var" or "effect" or "short-clip" or "elif" ||
            Work.Nodes.Locate(selected.Id) is not { } slot || !Session.CanRun)
        {
            Session.Notify(L("ChooseGroup"));
            return;
        }
        var old = Work.Versions.FirstOrDefault(v => v.VersionId == selected.VersionId);
        var siblings = Work.Nodes.Branch(slot);
        var count = siblings.Skip(slot.Index).TakeWhile(n => n.Kind is not ("var" or "effect" or "short-clip" or "elif")).Count();
        var form = new StackPanel { Spacing = 7 };
        var dialog = Dialog(publishVersion ? L("NewVersion") : L("Wrap"), form, 540, 640);
        var name = new TextBox { Name = "DefinitionName", Text = selected.Kind == "group" ? selected.Text : BlockPalette.Label(selected.Kind) };
        var version = new TextBox
        {
            Text = publishVersion && Version.TryParse(old?.Version, out var prior)
                ? $"{prior.Major}.{prior.Minor + 1}" : "1.0", Width = 98
        };
        form.Children.Add(Heading(L("NameVersion")));
        form.Children.Add(Pair(name, version));
        var selectedColor = old?.Color ?? colors[0];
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
        if (!publishVersion)
        {
            form.Children.Add(Heading(L("WrapThrough")));
            form.Children.Add(range);
        }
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
            foreach (var n in group.Children.Walk().Where(n => n.Kind != "group"))
            {
                var slots = EffectDesignScript.GetExpressions(n.Text);
                for (var i = 0; i < slots.Length; i++)
                {
                    var part = slots[i];
                    var port = group.Ports.FirstOrDefault(p => p.NodeId == n.Id && p.Index == i);
                    var check = new CheckBox { IsChecked = port != null, Content = n.Text };
                    var title = new TextBox { Text = port?.Name ?? $"{BlockPalette.Label(n.Kind)} {inputs.Count + 1}" };
                    var value = new TextBox { Width = 164, Text = part.Text };
                    fields.Children.Add(check);
                    fields.Children.Add(Pair(title, value));
                    inputs.Add((check, title, value, (port ?? new BlockPort { NodeId = n.Id, Index = i }) with { Value = part.Text }));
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
                if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(version.Text))
                {
                    error.Text = L("NameVersion");
                    return;
                }
                var all = inputs.Where(p => p.Use.IsChecked == true).Select(p => p.Binding with
                {
                    Name = p.Name.Text?.Trim() ?? "", DefaultValue = p.Default.Text?.Trim() ?? ""
                }).ToImmutableArray();
                if (all.Any(p => p.Name.Length == 0) || all.DistinctBy(p => p.Name).Count() != all.Length)
                {
                    error.Text = L("Unique");
                    return;
                }
                var group = Group() with { Ports = all };
                var defaults = EffectDesignPorts.Defaults(group);
                var block = EffectDesignBlocks.CreateVersion(defaults, publishVersion ? old : null, version.Text)
                    with { Color = selectedColor };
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
        var result = await dialog.ShowDialog<(EffectDesignNode Group, BlockVersion Version)?>(this);
        if (result is not { } chosen)
        {
            return;
        }
        var saved = await Session.Store.AddVersionAsync(chosen.Version, Work.Versions);
        await ReloadLibrary();
        if (!publishVersion && captured == Work.Nodes)
        {
            var (included, root) = EffectDesignBlocks.Include(Work, saved, library);
            var group = chosen.Group with { VersionId = root.VersionId };
            var replacement = siblings.RemoveRange(slot.Index, range.SelectedIndex + 1).Insert(slot.Index, group);
            Session.Edit(included with { Nodes = Work.Nodes.ReplaceBranch(slot, replacement), SelectedId = group.Id });
        }
        Refresh();
        Session.Notify(VersionLabel(saved));
    }
}
