using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Effects;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Exercise export navigation and selection through the modal window's actual controls.</summary>
public sealed class EffectLibraryExportNavigationUiTests
{
    [AvaloniaFact]
    public void ReviewingHiddenSelectionsRemovesUncheckedRowsAndReturnsToThePreviousSearch()
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(MixedSnapshot(), (_, _) => Task.FromResult(false));
        WithDialog(model, (dialog, items) =>
        {
            var search = UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch");
            var categories = UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories");
            var bright = model.StyleRoot.Children[0];
            var compact = model.StyleRoot.Children[1];
            var motion = Assert.Single(model.EffectRoot.Children);
            UiTestActions.Click(dialog, "EffectLibraryExportSelectAll");
            UiTestActions.Click(dialog, Checkbox(items, compact));
            TypeSearch(dialog, "Bright");
            Assert.Same(bright, Assert.Single(items.Items));
            Assert.Equal(2, model.SelectedCount);
            Assert.Equal(1, model.HiddenSelectedCount);

            UiTestActions.Click(dialog, "EffectLibraryExportReview");
            Pump(dialog);
            Assert.True(model.IsReviewing);
            Assert.Null(model.CurrentRoot);
            Assert.Null(categories.SelectedItem);
            Assert.Equal(string.Empty, search.Text);
            Assert.Equal(0, model.HiddenSelectedCount);
            Assert.Equal(new[] { model.StyleRoot, bright, model.EffectRoot, motion }, items.Items.Cast<EffectLibraryExportNode>());
            foreach (var group in new[] { model.StyleRoot, model.EffectRoot })
            {
                var heading = Assert.IsAssignableFrom<ListBoxItem>(items.ContainerFromItem(group));
                Assert.DoesNotContain(heading.GetVisualDescendants().OfType<CheckBox>(), box => box.IsEffectivelyVisible);
                Assert.Contains(heading.GetVisualDescendants().OfType<TextBlock>(), text => text.IsEffectivelyVisible && text.Text == group.Name);
            }
            Assert.True(Checkbox(items, bright).IsChecked);
            var hiddenSelection = Checkbox(items, motion);
            Assert.True(hiddenSelection.IsChecked);
            UiTestActions.Click(dialog, hiddenSelection);
            Pump(dialog);
            Assert.False(motion.IsChecked);
            Assert.Equal(1, model.SelectedCount);
            Assert.Equal(new[] { model.StyleRoot, bright }, items.Items.Cast<EffectLibraryExportNode>());
            Assert.True(Checkbox(items, bright).IsChecked);

            UiTestActions.Click(dialog, "EffectLibraryExportReview");
            Pump(dialog);
            Assert.False(model.IsReviewing);
            Assert.Same(model.StyleRoot, model.CurrentRoot);
            Assert.Same(model.StyleRoot, categories.SelectedItem);
            Assert.Equal("Bright", search.Text);
            Assert.Same(bright, Assert.Single(items.Items));
            Assert.True(Checkbox(items, bright).IsChecked);
        });
    }

    [AvaloniaFact]
    public void SearchingInsideReviewPreservesTheOriginalCategoryAndPartialSelection()
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(MixedSnapshot(), (_, _) => Task.FromResult(false));
        WithDialog(model, (dialog, items) =>
        {
            var bright = model.StyleRoot.Children[0];
            var compact = model.StyleRoot.Children[1];
            var motion = Assert.Single(model.EffectRoot.Children);
            UiTestActions.Click(dialog, "EffectLibraryExportSelectAll");
            UiTestActions.Click(dialog, Checkbox(items, compact));
            Assert.Null(HeaderCheckbox(dialog, model.StyleRoot).IsChecked);
            UiTestActions.Click(dialog, "EffectLibraryExportReview");
            TypeSearch(dialog, "Motion");
            Assert.True(model.IsReviewing);
            Assert.Null(model.CurrentRoot);
            Assert.Equal(new[] { model.EffectRoot, motion }, items.Items.Cast<EffectLibraryExportNode>());
            Assert.True(Checkbox(items, motion).IsChecked);
            Assert.Equal(1, model.HiddenSelectedCount);

            UiTestActions.Click(dialog, "EffectLibraryExportReview");
            Pump(dialog);
            Assert.False(model.IsReviewing);
            Assert.Same(model.StyleRoot, model.CurrentRoot);
            Assert.Same(model.StyleRoot, UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories").SelectedItem);
            Assert.Equal(string.Empty, UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch").Text);
            Assert.Null(HeaderCheckbox(dialog, model.StyleRoot).IsChecked);
            Assert.True(Checkbox(items, bright).IsChecked);
            Assert.False(Checkbox(items, compact).IsChecked);
            Assert.True(motion.IsChecked);
            Assert.Equal(2, model.SelectedCount);
            Assert.Equal(0, model.HiddenSelectedCount);
        });
    }

    [AvaloniaFact]
    public void ChoosingANonMatchingCategoryExitsReviewWithoutRedirectingTheRestoredSearch()
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(MixedSnapshot(), (_, _) => Task.FromResult(false));
        WithDialog(model, (dialog, items) =>
        {
            var categories = UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories");
            var motion = Assert.Single(model.EffectRoot.Children);
            UiTestActions.Click(dialog, "EffectLibraryExportSelectAll");
            TypeSearch(dialog, "Bright");
            UiTestActions.Click(dialog, "EffectLibraryExportReview");
            TypeSearch(dialog, "Compact");
            Assert.True(model.IsReviewing);
            Assert.Empty(model.EffectRoot.Children);
            var category = Assert.IsAssignableFrom<ListBoxItem>(categories.ContainerFromItem(model.EffectRoot));
            var point = category.TranslatePoint(new Point(category.Bounds.Width / 2, category.Bounds.Height / 2), dialog)!.Value;
            dialog.MouseDown(point, MouseButton.Left);
            dialog.MouseUp(point, MouseButton.Left);
            Pump(dialog);
            Assert.False(model.IsReviewing);
            Assert.Same(model.EffectRoot, model.CurrentRoot);
            Assert.Same(model.EffectRoot, categories.SelectedItem);
            Assert.Equal("Bright", UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch").Text);
            Assert.Empty(items.Items);
            Assert.False(HeaderCheckbox(dialog, model.EffectRoot).IsEffectivelyEnabled);
            Assert.Equal(3, model.SelectedCount);
            Assert.Equal(2, model.HiddenSelectedCount);

            UiTestActions.Click(dialog, "EffectLibraryExportClearSearch");
            Pump(dialog);
            Assert.Same(model.EffectRoot, model.CurrentRoot);
            Assert.Same(motion, Assert.Single(items.Items));
            Assert.True(Checkbox(items, motion).IsChecked);
            Assert.True(HeaderCheckbox(dialog, model.EffectRoot).IsChecked);
        });
    }

    [AvaloniaFact]
    public void LargeVoiceLibraryVirtualizesCollapsedRolesAndRestoresManualExpansionAfterSearch()
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(VoiceSnapshot(environment), (_, _) => Task.FromResult(false));
        WithDialog(model, (dialog, items) =>
        {
            var roles = model.Roots[2].AllChildren;
            var first = roles[0];
            var last = roles[^1];
            var samples = Assert.Single(first.AllChildren);
            var match = Assert.Single(last.Leaves);
            Assert.Same(model.Roots[2], model.CurrentRoot);
            Assert.All(roles, role => Assert.False(role.IsExpanded));
            Assert.Equal(roles, items.Items.Cast<EffectLibraryExportNode>());
            Assert.IsType<VirtualizingStackPanel>(items.ItemsPanelRoot);
            Assert.InRange(items.GetRealizedContainers().Count(), 1, roles.Length - 1);
            Assert.Null(items.ContainerFromItem(last));

            TypeSearch(dialog, "Role 1");
            var matchingRoles = roles.Where(role => role.Name.StartsWith("Role 1", StringComparison.Ordinal)).ToArray();
            Assert.Equal(matchingRoles, items.Items.Cast<EffectLibraryExportNode>());
            Assert.All(matchingRoles, role => Assert.False(role.IsExpanded));
            Assert.InRange(items.GetRealizedContainers().Count(), 1, matchingRoles.Length - 1);
            UiTestActions.Click(dialog, "EffectLibraryExportClearSearch");
            Pump(dialog);
            Assert.Equal(roles, items.Items.Cast<EffectLibraryExportNode>());

            var firstRow = Assert.IsAssignableFrom<ListBoxItem>(items.ContainerFromItem(first));
            UiTestActions.Click(dialog, UiTestActions.Find<Button>(firstRow, "EffectLibraryExportExpand"));
            Pump(dialog);
            Assert.True(first.IsExpanded);
            Assert.Same(samples, items.Items[1]);
            Assert.Equal(first.Subtree.Concat(roles.Skip(1)), items.Items.Cast<EffectLibraryExportNode>());
            var sectionRow = Assert.IsAssignableFrom<ListBoxItem>(items.ContainerFromItem(samples));
            UiTestActions.Click(dialog, UiTestActions.Find<Button>(sectionRow, "EffectLibraryExportExpand"));
            Pump(dialog);
            Assert.False(samples.IsExpanded);
            var manualRows = roles.Skip(1).Prepend(samples).Prepend(first).ToArray();
            Assert.Equal(manualRows, items.Items.Cast<EffectLibraryExportNode>());
            Assert.Equal(0, model.SelectedCount);

            TypeSearch(dialog, "finale.wav");
            Assert.True(last.IsExpanded);
            Assert.Equal(last.Subtree, items.Items.Cast<EffectLibraryExportNode>());
            Assert.False(Checkbox(items, match).IsChecked);
            UiTestActions.Click(dialog, "EffectLibraryExportClearSearch");
            Pump(dialog);
            Assert.True(first.IsExpanded);
            Assert.False(samples.IsExpanded);
            Assert.False(last.IsExpanded);
            Assert.Equal(manualRows, items.Items.Cast<EffectLibraryExportNode>());
            Assert.InRange(items.GetRealizedContainers().Count(), 1, roles.Length - 1);
        });
    }

    [AvaloniaFact]
    public void ProfileOnlyRolesAlignWithExpandableRolesAndCountAsOneExportItem()
    {
        using var environment = new UiTestEnvironment();
        var populated = VoiceSnapshot(environment).Voices[0];
        var empty = new SpeakerVoiceProfile(SpeakerVoiceLibraryService.CreateRole("星熊uru"), []);
        using var model = new EffectLibraryExportDialogViewModel(new() { Voices = [populated, empty] }, (_, _) => Task.FromResult(false));
        WithDialog(model, (dialog, items) =>
        {
            var root = model.Roots[2];
            var role = Checkbox(items, root.Children[0]);
            var profile = Checkbox(items, root.Children[1]);
            var roleLabel = UiTestActions.Find<TextBlock>(role, "EffectLibraryExportName");
            var profileLabel = UiTestActions.Find<TextBlock>(profile, "EffectLibraryExportName");
            var profileDetails = UiTestActions.Find<TextBlock>(profile, "EffectLibraryExportDetails");
            foreach (var language in new[] { "zh-CN", "ja-JP", "en-US" })
            {
                Localization.SetLanguage(language);
                Pump(dialog);
                Assert.Equal(role.TranslatePoint(default, items)!.Value.X, profile.TranslatePoint(default, items)!.Value.X);
                Assert.Equal(roleLabel.TranslatePoint(default, items)!.Value.X, profileLabel.TranslatePoint(default, items)!.Value.X);
                Assert.Equal(roleLabel.FontWeight, profileLabel.FontWeight);
                Assert.Contains(profile.GetVisualDescendants().OfType<TextBlock>(), text =>
                    text.IsEffectivelyVisible && text.Text == Localization.Get("EffectLibrary.ExportProfileOnly"));
                Assert.Equal(Localization.Format("EffectLibrary.ExportVisibleGroupSummary", 0, 1), profileDetails.Text);
            }
            UiTestActions.Click(dialog, profile);
            Pump(dialog);
            Assert.Equal(1, model.SelectedCount);
            Assert.Equal(2, model.TotalCount);
            Assert.Null(HeaderCheckbox(dialog, root).IsChecked);
            Assert.Equal(Localization.Format("EffectLibrary.ExportVisibleGroupSummary", 1, 1), profileDetails.Text);
            Assert.False(role.IsChecked);
        });
    }

    [AvaloniaFact]
    public void DirectSampleExportRevealsTheSelectedLeafAtTheEndOfALargeLibrary()
    {
        using var environment = new UiTestEnvironment();
        var snapshot = VoiceSnapshot(environment);
        var target = snapshot.Voices[^1];
        using var model = new EffectLibraryExportDialogViewModel(snapshot, (_, _) => Task.FromResult(false),
            selection: new(target.Speaker.Id, target.Samples[0].Sha256, null));
        WithDialog(model, (_, items) =>
        {
            var role = model.Roots[2].AllChildren[^1];
            var sample = Assert.Single(role.Leaves);
            Assert.True(role.IsExpanded);
            Assert.True(Assert.Single(role.AllChildren).IsExpanded);
            Assert.Equal(1, model.SelectedCount);
            Assert.Same(sample, model.Rows[^1]);
            var selected = Checkbox(items, sample);
            Assert.True(selected.IsChecked);
            var center = selected.TranslatePoint(new Point(selected.Bounds.Width / 2, selected.Bounds.Height / 2), items);
            Assert.True(center.HasValue && new Rect(items.Bounds.Size).Contains(center.Value));
        });
    }

    private static EffectLibrarySnapshot MixedSnapshot()
    {
        return new()
        {
            Styles = new() { Presets = [new(Guid.NewGuid(), "Bright", new()), new(Guid.NewGuid(), "Compact", new())] },
            Effects = new() { Presets = [new(Guid.NewGuid(), "Motion", BuiltinEffectScripts.Get("fade-in").Source)] }
        };
    }

    private static EffectLibrarySnapshot VoiceSnapshot(UiTestEnvironment environment)
    {
        var path = Path.Combine(environment.DirectoryPath, "shared.wav");
        SpeakerWaveFile.Write(path, new float[SpeakerWaveFile.SAMPLE_RATE * 4]);
        var shared = new SpeakerVoiceClip([.. File.ReadAllBytes(path)], DateTimeOffset.UnixEpoch, new(SpeakerVoiceOriginKind.FILE, "shared.wav"));
        var finale = new SpeakerVoiceClip(shared.WavData, DateTimeOffset.UnixEpoch, new(SpeakerVoiceOriginKind.FILE, "finale.wav"));
        const int ROLE_COUNT = 256;
        return new()
        {
            Voices = [.. Enumerable.Range(1, ROLE_COUNT).Select(index =>
                new SpeakerVoiceProfile(SpeakerVoiceLibraryService.CreateRole($"Role {index:D3}"), [index == ROLE_COUNT ? finale : shared]))]
        };
    }

    private static void TypeSearch(EffectLibraryExportDialog dialog, string query)
    {
        var search = UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch");
        Assert.True(search.Focus());
        dialog.KeyTextInput(query);
        Pump(dialog);
        Assert.Equal(query, search.Text);
    }

    private static CheckBox HeaderCheckbox(EffectLibraryExportDialog dialog, EffectLibraryExportNode root)
    {
        return Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(),
            control => control.IsEffectivelyVisible && ReferenceEquals(control.DataContext, root));
    }

    private static CheckBox Checkbox(ListBox items, EffectLibraryExportNode node)
    {
        var row = Assert.IsAssignableFrom<ListBoxItem>(items.ContainerFromItem(node));
        return Assert.Single(row.GetVisualDescendants().OfType<CheckBox>(),
            control => control.IsEffectivelyVisible && ReferenceEquals(control.DataContext, node));
    }

    private static void WithDialog(EffectLibraryExportDialogViewModel model, Action<EffectLibraryExportDialog, ListBox> inspect)
    {
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model) { Width = 600, Height = 680 };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            inspect(dialog, UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportItems"));
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
