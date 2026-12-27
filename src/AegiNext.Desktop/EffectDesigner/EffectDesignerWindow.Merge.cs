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
    partial void AddBatchAction(StackPanel actions)
    {
        var command = ActionButton(L("Versions"), () => _ = Guard(BatchDialog));
        command.Name = "BlockVersions";
        actions.Children.Add(command);
    }

    partial void AddUpdates(EffectDesignNode node, BlockVersion original, StackPanel panel)
    {
        var versions = library.Concat(Work.Versions).Where(v => v.BlockId == original.BlockId && v.VersionId != original.VersionId)
            .DistinctBy(v => v.VersionId).ToArray();
        if (versions.Length == 0)
        {
            return;
        }
        panel.Children.Add(Heading(L("Compare")));
        foreach (var target in versions)
        {
            var button = ActionButton(VersionLabel(target), () => _ = Guard(async () =>
            {
                var (candidate, incoming) = EffectDesignBlocks.Include(Work, target, library.AddRange(Work.Versions).DistinctBy(v => v.VersionId).ToImmutableArray());
                var current = Work.Nodes.Walk().Single(n => n.Id == node.Id);
                var result = await Compare(candidate, original, current, incoming);
                if (result == null)
                {
                    return;
                }
                Session.Edit(Work with { Nodes = result.Value.Nodes, Versions = candidate.Versions });
                Refresh();
            }));
            button.Name = "CompareBlock";
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(button);
        }
    }

    private async Task<(ImmutableArray<EffectDesignNode> Nodes, Dictionary<Guid, bool> Choices)?> Compare(
        EffectDesignDocument document, BlockVersion original, EffectDesignNode local, BlockVersion target)
    {
        var panel = new StackPanel { Spacing = 8 };
        var dialog = Dialog(L("Compare"), panel, 920, 780);
        var columns = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 8 };
        panel.Children.Add(columns);
        void Column(int index, string title, ImmutableArray<EffectDesignNode> nodes)
        {
            var list = new StackPanel { Spacing = 4 };
            list.Children.Add(Heading(title));
            foreach (var item in nodes.Walk())
            {
                var line = new TextBlock { Text = item.Text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
                list.Children.Add(new Border
                {
                    Background = new SolidColorBrush(BlockCanvas.Hue(item.Kind)), CornerRadius = new(6),
                    Child = line, Padding = new Thickness(8, 4)
                });
            }
            var scroll = new ScrollViewer { Content = list, MaxHeight = 185 };
            Grid.SetColumn(scroll, index);
            columns.Children.Add(scroll);
        }
        Column(0, L("Original") + " · " + VersionLabel(original), original.Nodes);
        Column(1, L("LocalChoice"), local.Children);
        Column(2, L("Incoming") + " · " + VersionLabel(target), target.Nodes);
        var choices = new Dictionary<Guid, bool>();
        var baseline = EffectDesignMerge.Preview(original, local, target);
        var before = new EffectDesignerPreview();
        var after = new EffectDesignerPreview();
        before.UseComparisonMode();
        after.UseComparisonMode();
        var position = new Slider { Minimum = 0, Maximum = 1, Value = .31, MinHeight = 28 };
        var message = Heading("");
        var accept = ActionButton(L("ConfirmUpdate"), () => dialog.Close(true));
        accept.Name = "ConfirmMerge";
        accept.Classes.Add("accent");
        var candidate = document.Nodes;
        try
        {
            before.Initialize(null, context);
            after.Initialize(null, context);
            before.UpdateSource(EffectDesignScript.Export(document.Nodes));
            foreach (var conflict in baseline.Conflicts)
            {
                var row = new Grid { ColumnDefinitions = new("*,*,*"), ColumnSpacing = 8 };
                var reference = Heading(conflict.Original);
                row.Children.Add(reference);
                var localOption = new RadioButton { Content = new TextBlock { Text = conflict.Local, TextWrapping = TextWrapping.Wrap } };
                var remoteOption = new RadioButton { Content = new TextBlock { Text = conflict.Incoming, TextWrapping = TextWrapping.Wrap } };
                localOption.GroupName = remoteOption.GroupName = conflict.Id.ToString("N");
                Grid.SetColumn(localOption, 1);
                Grid.SetColumn(remoteOption, 2);
                row.Children.Add(localOption);
                row.Children.Add(remoteOption);
                localOption.IsCheckedChanged += (_, _) => Decide(localOption, false);
                remoteOption.IsCheckedChanged += (_, _) => Decide(remoteOption, true);
                panel.Children.Add(row);
                void Decide(RadioButton option, bool incoming)
                {
                    if (option.IsChecked == true)
                    {
                        choices[conflict.Id] = incoming;
                        Update();
                    }
                }
            }
            var screens = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8 };
            Grid.SetColumn(after, 1);
            screens.Children.Add(before);
            screens.Children.Add(after);
            panel.Children.Add(Heading(L("CompareFrames")));
            panel.Children.Add(screens);
            panel.Children.Add(position);
            panel.Children.Add(message);
            panel.Children.Add(accept);
            position.ValueChanged += (_, _) => Seek();
            dialog.Opened += (_, _) => Seek();
            Update();
            if (await dialog.ShowDialog<bool>(this) && accept.IsEnabled)
            {
                return (candidate, choices);
            }
            return null;

            void Seek()
            {
                before.SeekFraction(position.Value);
                after.SeekFraction(position.Value);
            }

            void Update()
            {
                accept.IsEnabled = false;
                try
                {
                    var merged = EffectDesignMerge.Preview(original, local, target, choices);
                    candidate = document.Nodes.Update(local.Id, _ => merged.Node);
                    after.UpdateSource(EffectDesignScript.Export(candidate));
                    Seek();
                    message.Text = Localization.Format("EffectDesigner.ConflictCount", merged.Conflicts.Length);
                    accept.IsEnabled = merged.Conflicts.IsEmpty && document.Drafts.IsEmpty;
                }
                catch (Exception ex)
                {
                    message.Text = ex.Message;
                }
            }
        }
        finally
        {
            before.Dispose();
            after.Dispose();
            await Task.WhenAll(before.DisposalCompletion, after.DisposalCompletion);
        }
    }

    private async Task BatchDialog()
    {
        if (!await Session.FlushAsync())
        {
            return;
        }
        var docs = await Session.Store.ListAsync();
        var catalog = await Session.Store.ListVersionsAsync();
        var batches = await Session.Store.ListBatchesAsync();
        var panel = new StackPanel { Spacing = 8 };
        var dialog = Dialog(L("Versions"), panel, 700, 640);
        var versions = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = catalog.Select(VersionLabel).ToArray(),
            SelectedIndex = catalog.Length - 1
        };
        var list = new StackPanel { Spacing = 6 };
        panel.Children.Add(Heading(L("SelectVersion")));
        panel.Children.Add(versions);
        panel.Children.Add(list);
        void ShowWorks()
        {
            list.Children.Clear();
            if (versions.SelectedIndex < 0)
            {
                list.Children.Add(Heading(L("ChooseVersion")));
                return;
            }
            var target = catalog[versions.SelectedIndex];
            var choices = new Dictionary<Guid, CheckBox>();
            foreach (var doc in docs)
            {
                var eligible = doc.Versions.Where(v => v.BlockId == target.BlockId && v.BranchId == target.BranchId &&
                    v.VersionId != target.VersionId && v.Version != target.Version &&
                    (!Version.TryParse(v.Version, out var old) || !Version.TryParse(target.Version, out var next) || old < next))
                    .ToDictionary(v => v.VersionId);
                var refs = doc.Nodes.Walk().Where(n => n.VersionId is { } id && eligible.ContainsKey(id)).ToList();
                if (refs.Count == 0)
                {
                    continue;
                }
                var check = new CheckBox { Content = doc.Name, IsChecked = false };
                choices.Add(doc.WorkId, check);
                list.Children.Add(check);
                foreach (var node in refs)
                {
                    var original = eligible[node.VersionId!.Value];
                    var conflicts = EffectDesignMerge.Preview(original, node, target).Conflicts;
                    var label = Localization.Format("EffectDesigner.ConflictCount", conflicts.Length);
                    list.Children.Add(Heading($"   {original.Name} · v{original.Version} › v{target.Version} · {node.Id.ToString("N")[..6]} · {label}"));
                }
            }
            if (choices.Count == 0)
            {
                list.Children.Add(Heading(L("NoMatches")));
                return;
            }
            var apply = ActionButton(L("BatchApply"), () =>
            {
                var ids = choices.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToArray();
                if (ids.Length > 0)
                {
                    dialog.Close((Func<Task<EffectDesignBatch>>)(() => Session.Store.UpdateCheckedAsync(target, catalog,
                        docs.Where(d => ids.Contains(d.WorkId)).ToDictionary(d => d.WorkId, d => d.Revision))));
                }
            });
            apply.Classes.Add("accent");
            list.Children.Add(apply);
        }
        versions.SelectionChanged += (_, _) => ShowWorks();
        ShowWorks();
        panel.Children.Add(Heading(L("Batches")));
        foreach (var batch in batches)
        {
            var row = new StackPanel { Spacing = 5 };
            var header = $"{batch.CreatedAt.LocalDateTime:g} · {VersionLabel(batch.Target)}";
            foreach (var item in batch.Items)
            {
                var label = item.WorkName + " · " + item.NodeId.ToString("N")[..6];
                if (item.Skipped || item.RolledBack || item.Applied || item.Conflicts.IsEmpty)
                {
                    row.Children.Add(Heading(label + " · " + L(item.Skipped ? "Skipped" : item.RolledBack ? "Reverted" : "Applied")));
                    continue;
                }
                row.Children.Add(ActionButton(label + " · " + L("Resolve"), () =>
                    dialog.Close((Func<Task<EffectDesignBatch>>)(async () =>
                    {
                        var doc = await Session.Store.LoadAsync(item.WorkId);
                        var local = doc.Nodes.Walk().FirstOrDefault(n => n.Id == item.NodeId);
                        var original = doc.Versions.FirstOrDefault(v => v.VersionId == local?.VersionId);
                        if (local == null || original == null)
                        {
                            throw new InvalidOperationException(L("CompareAgain"));
                        }
                        var result = await Compare(doc, original, local, batch.Target);
                        return result == null ? batch : await Session.Store.ResolveAsync(batch.BatchId,
                            item.WorkId, item.NodeId, result.Value.Choices);
                    }))));
            }
            if (batch.Items.Any(i => i.Applied && !i.RolledBack && !i.Skipped))
            {
                row.Children.Add(ActionButton(L("Rollback"), () =>
                    dialog.Close((Func<Task<EffectDesignBatch>>)(() => Session.Store.RollbackAsync(batch.BatchId)))));
            }
            panel.Children.Add(new Expander { Header = header, Content = row, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
        var action = await dialog.ShowDialog<Func<Task<EffectDesignBatch>>?>(this);
        if (action == null)
        {
            return;
        }
        var surface = (Control)Content!;
        EffectDesignBatch result;
        surface.IsEnabled = false;
        try
        {
            result = await action();
        }
        finally
        {
            surface.IsEnabled = true;
        }
        if (result.Items.Any(i => i.WorkId == Work.WorkId && (i.Applied || i.RolledBack)))
        {
            OpenDocument(await Session.Store.LoadAsync(Work.WorkId));
        }
        Session.Notify(Localization.Format("EffectDesigner.BatchResult",
            result.Items.Count(i => i.Applied && !i.RolledBack && !i.Skipped),
            result.Items.Count(i => !i.Conflicts.IsEmpty && !i.Skipped),
            result.Items.Count(i => i.Skipped), result.Items.Count(i => i.RolledBack)));
    }
}
