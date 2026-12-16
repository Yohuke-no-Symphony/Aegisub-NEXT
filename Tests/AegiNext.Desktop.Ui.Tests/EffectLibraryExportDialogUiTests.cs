using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Core.Effects;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the true selection in the export modal window, format synchronization, input, and closing boundaries.</summary>
public sealed class EffectLibraryExportDialogUiTests
{
    [AvaloniaTheory]
    [InlineData("en-US", "Exclude fonts", false)]
    [InlineData("zh-CN", "不导出字体", false)]
    [InlineData("ja-JP", "フォントを含めない", false)]
    [InlineData("en-US", "Exclude fonts", true)]
    [InlineData("zh-CN", "不导出字体", true)]
    [InlineData("ja-JP", "フォントを含めない", true)]
    public async Task FontToggleExportsMetadataOnlyAndStaysVisibleAtMinimumSize(string language, string label, bool dark)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        EffectLibraryExportRequest? exported = null;
        await using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (request, _) =>
        {
            exported = request;
            return Task.FromResult(false);
        });
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model)
        {
            Width = 600, Height = 680, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var toggle = UiTestActions.Find<ToggleSwitch>(dialog, "EffectLibraryExportWithoutFonts");
            Assert.Equal(label, Avalonia.Automation.AutomationProperties.GetName(toggle));
            Assert.False(toggle.IsChecked);
            Assert.False(toggle.IsEffectivelyEnabled);
            UiTestActions.Click(dialog, Checkbox(dialog, model.StyleRoot.Children[0]));
            Assert.True(toggle.IsEffectivelyEnabled);
            Assert.True(new Rect(dialog.ClientSize).Contains(BoundsIn(toggle, dialog)));
            UiTestActions.Click(dialog, toggle);
            Assert.True(model.ExcludeFonts);
            Search(dialog, "missing");
            Assert.True(toggle.IsEffectivelyEnabled);
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            await model.Completion;
            Assert.False(exported!.IncludeFonts);
            Assert.Single(exported.Styles);
            UiTestActions.Click(dialog, "EffectLibraryExportSelectNone");
            Assert.False(toggle.IsEffectivelyEnabled);
            Assert.True(toggle.IsChecked);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>Category headers and material rows keep names and muted details on a single line.</summary>
    [AvaloniaTheory]
    [InlineData("en-US", false)]
    [InlineData("zh-CN", false)]
    [InlineData("ja-JP", false)]
    [InlineData("en-US", true)]
    [InlineData("zh-CN", true)]
    [InlineData("ja-JP", true)]
    public void CategoryRowsKeepNamesAndDetailsOnOneLineWithTheirExistingColors(string language, bool dark)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var snapshot = Snapshot();
        using var model = new EffectLibraryExportDialogViewModel(snapshot, (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model)
        {
            Width = 600,
            Height = 680,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var items = UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportItems");
            foreach (var root in model.Roots)
            {
                SelectCategory(dialog, root);
                Assert.Equal(root.Children, items.Items.Cast<EffectLibraryExportNode>());
                foreach (var node in root.Children.Prepend(root))
                {
                    var checkbox = Checkbox(dialog, node);
                    var label = UiTestActions.Find<TextBlock>(checkbox, "EffectLibraryExportName");
                    var details = UiTestActions.Find<TextBlock>(checkbox, "EffectLibraryExportDetails");
                    Assert.Single(label.TextLayout.TextLines);
                    Assert.InRange(checkbox.Bounds.Height, 1, 36);
                    Assert.Equal(node.Name, label.Text);
                    Assert.Equal(node.Details, details.Text);
                    var primary = Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground);
                    Assert.Contains(label.TextLayout.TextLines.SelectMany(line => line.TextRuns),
                        run => run.Properties?.ForegroundBrush is ISolidColorBrush brush && brush.Color == primary.Color);
                    Assert.Equal(11, details.FontSize);
                    var muted = Assert.IsAssignableFrom<ISolidColorBrush>(label.FindResource(label.ActualThemeVariant, "PreviewMuted"));
                    Assert.Equal(muted.Color, Assert.IsAssignableFrom<ISolidColorBrush>(details.Foreground).Color);
                    if (node.HasDetails)
                    {
                        Assert.Single(details.TextLayout.TextLines);
                        var nameBounds = BoundsIn(label, dialog);
                        var detailBounds = BoundsIn(details, dialog);
                        Assert.True(nameBounds.Right <= detailBounds.Left);
                        Assert.InRange(Math.Abs(nameBounds.Center.Y - detailBounds.Center.Y), 0, 1);
                        Assert.Contains(details.TextLayout.TextLines.SelectMany(line => line.TextRuns),
                            run => run.Properties?.ForegroundBrush is ISolidColorBrush brush && brush.Color == muted.Color);
                    }
                }
            }
            SelectCategory(dialog, model.StyleRoot);
            UiTestActions.Click(dialog, "EffectLibraryExportSelectAll");
            var rootDetails = UiTestActions.Find<TextBlock>(Checkbox(dialog, model.StyleRoot), "EffectLibraryExportDetails");
            Assert.Equal(model.StyleRoot.Details, rootDetails.Text);
            Assert.True(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected").IsEffectivelyEnabled);
            Assert.Null(dialog.FindControl<TextBlock>("EffectLibraryExportSelectionSummary"));
            SelectCategory(dialog, model.EffectRoot);
            Search(dialog, "missing");
            var emptyRoot = Checkbox(dialog, model.EffectRoot);
            Assert.False(emptyRoot.IsEffectivelyEnabled);
            var emptyDetails = UiTestActions.Find<TextBlock>(emptyRoot, "EffectLibraryExportDetails");
            Assert.Single(emptyDetails.TextLayout.TextLines);
            Assert.Equal(model.EffectRoot.Details, emptyDetails.Text);
            UiTestActions.Click(dialog, "EffectLibraryExportClearSearch");
            Assert.Equal(4, model.SelectedCount);
            Assert.Equal(4, model.VisibleCount);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>The search icon is located along the same line as the square selection icon. At the bottom, there are options for actions. Selected words and input focus areas remain intact.</summary>
    [AvaloniaTheory]
    [InlineData("en-US", 600, false)]
    [InlineData("zh-CN", 600, false)]
    [InlineData("ja-JP", 600, false)]
    [InlineData("en-US", 900, false)]
    [InlineData("zh-CN", 900, false)]
    [InlineData("ja-JP", 900, false)]
    [InlineData("en-US", 600, true)]
    [InlineData("zh-CN", 600, true)]
    [InlineData("ja-JP", 600, true)]
    [InlineData("en-US", 900, true)]
    [InlineData("zh-CN", 900, true)]
    [InlineData("ja-JP", 900, true)]
    public void SearchAndSelectionIconsAlignAndClearingSearchPreservesSelection(string language, double width, bool dark)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model)
        {
            Width = width,
            Height = 680,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var input = UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch");
            var selectAll = UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelectAll");
            var selectNone = UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelectNone");
            var cancel = UiTestActions.Find<Button>(dialog, "EffectLibraryExportCancel");
            var export = UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected");
            Assert.Null(dialog.FindControl<TextBlock>("EffectLibraryExportSavedHint"));
            Assert.Null(dialog.FindControl<Button>("EffectLibraryExportAll"));
            Assert.Null(dialog.FindControl<Button>("EffectLibraryExportSelectVisible"));
            Assert.Null(dialog.FindControl<Button>("EffectLibraryExportClearSelection"));
            var inputBounds = BoundsIn(input, dialog);
            foreach (var button in new[] { selectAll, selectNone })
            {
                var bounds = BoundsIn(button, dialog);
                Assert.Equal(bounds.Width, bounds.Height, 3);
                Assert.InRange(Math.Abs(inputBounds.Center.Y - bounds.Center.Y), 0, 0.5);
                Assert.True(bounds.Left >= inputBounds.Right + 7);
                var icon = Assert.Single(button.GetVisualDescendants().OfType<MaterialIcon>());
                Assert.Equal(bounds.Center.X, BoundsIn(icon, dialog).Center.X, 3);
                Assert.Equal(bounds.Center.Y, BoundsIn(icon, dialog).Center.Y, 3);
                Assert.False(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(button)));
                Assert.Equal(Avalonia.Automation.AutomationProperties.GetName(button), ToolTip.GetTip(button));
            }
            Assert.Equal(BoundsIn(selectAll, dialog).Height, BoundsIn(selectNone, dialog).Height, 3);
            Assert.Equal(MaterialIconKind.CheckboxMultipleMarkedOutline, Assert.Single(selectAll.GetVisualDescendants().OfType<MaterialIcon>()).Kind);
            Assert.Equal(MaterialIconKind.CheckboxMultipleBlankOutline, Assert.Single(selectNone.GetVisualDescendants().OfType<MaterialIcon>()).Kind);
            Assert.True(BoundsIn(selectAll, dialog).Right + 7 <= BoundsIn(selectNone, dialog).Left);
            var cancelBounds = BoundsIn(cancel, dialog);
            var exportBounds = BoundsIn(export, dialog);
            Assert.Equal(cancelBounds.Top, exportBounds.Top, 3);
            Assert.Equal(cancelBounds.Height, exportBounds.Height, 3);
            Assert.True(cancelBounds.Right + 7 <= exportBounds.Left);
            Assert.False(export.IsEffectivelyEnabled);
            Search(dialog, "missing");
            Assert.Equal(0, model.VisibleCount);
            UiTestActions.Click(dialog, selectAll);
            Assert.Equal(4, model.SelectedCount);
            Assert.True(export.IsEffectivelyEnabled);
            Assert.Equal(exportBounds, BoundsIn(export, dialog));
            var clear = UiTestActions.Find<Button>(dialog, "EffectLibraryExportClearSearch");
            Assert.True(clear.IsEffectivelyVisible);
            Assert.Equal(MaterialIconKind.Close, Assert.Single(clear.GetVisualDescendants().OfType<MaterialIcon>()).Kind);
            Assert.True(input.Focus());
            var clearBounds = BoundsIn(clear, dialog);
            Assert.True(BoundsIn(input, dialog).Contains(clearBounds));
            Assert.Equal(clearBounds.Width, clearBounds.Height, 3);
            UiTestActions.Click(dialog, clear);
            Assert.Equal(string.Empty, input.Text);
            Assert.Equal(string.Empty, model.SearchText);
            Assert.Same(input, dialog.FocusManager!.GetFocusedElement());
            Assert.Equal(4, model.SelectedCount);
            Assert.Equal(4, model.VisibleCount);
            Assert.False(clear.IsEffectivelyVisible);
            UiTestActions.Click(dialog, selectNone);
            Assert.Equal(0, model.SelectedCount);
            Assert.False(export.IsEffectivelyEnabled);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>When clicking on a partial group, only the visible items are affected. Selecting all items or none of them will include the hidden materials.</summary>
    [AvaloniaFact]
    public void PointerCheckboxesDerivePartialStateAndSelectOnlyVisibleMatches()
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            Assert.Same(model.StyleRoot, model.CurrentRoot);
            Assert.Same(model.StyleRoot, UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories").SelectedItem);
            var items = UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportItems");
            Assert.Equal(model.StyleRoot.Children, items.Items.Cast<EffectLibraryExportNode>());
            Assert.False(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected").IsEffectivelyEnabled);
            var bright = model.StyleRoot.Children[0];
            var compact = model.StyleRoot.Children[1];
            UiTestActions.Click(dialog, Checkbox(dialog, bright));
            Assert.True(bright.IsChecked);
            Assert.Null(Checkbox(dialog, model.StyleRoot).IsChecked);
            SelectCategory(dialog, model.EffectRoot);
            Assert.Equal(model.EffectRoot.Children, items.Items.Cast<EffectLibraryExportNode>());
            Assert.False(Checkbox(dialog, model.EffectRoot).IsChecked);
            Search(dialog, "COMPACT");
            Assert.Same(model.StyleRoot, model.CurrentRoot);
            Assert.Same(compact, Assert.Single(items.Items));
            Assert.False(Checkbox(dialog, compact).IsChecked);
            Assert.Equal(1, model.HiddenSelectedCount);
            UiTestActions.Click(dialog, "EffectLibraryExportClearSearch");
            Assert.True(Checkbox(dialog, bright).IsChecked);
            Assert.Null(Checkbox(dialog, model.StyleRoot).IsChecked);
            UiTestActions.Click(dialog, Checkbox(dialog, model.StyleRoot));
            Assert.True(Checkbox(dialog, model.StyleRoot).IsChecked);
            Assert.True(Checkbox(dialog, compact).IsChecked);
            Search(dialog, "COMPACT");
            Assert.Single(model.StyleRoot.Children);
            UiTestActions.Click(dialog, Checkbox(dialog, model.StyleRoot));
            Assert.False(compact.IsChecked);
            Assert.True(bright.IsChecked);
            Assert.Equal(1, model.HiddenSelectedCount);
            UiTestActions.Click(dialog, "EffectLibraryExportSelectAll");
            Assert.Equal(4, model.SelectedCount);
            Assert.Equal(3, model.HiddenSelectedCount);
            Assert.Null(dialog.FindControl<TextBlock>("EffectLibraryExportSelectionSummary"));
            UiTestActions.Click(dialog, "EffectLibraryExportSelectNone");
            Assert.False(bright.IsChecked);
            Assert.False(compact.IsChecked);
            Assert.Equal(0, model.SelectedCount);
            Assert.All(model.Roots.SelectMany(root => root.AllChildren), node => Assert.False(node.IsChecked));
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>It can be seen that ComboBox retreats to the packet format chosen in the mix. After canceling the style, it can re-select the source code, and the search retains the format.</summary>
    [AvaloniaFact]
    public void VisibleFormatChoiceTracksSourceEligibilityAndSurvivesSearchUpdates()
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var effect = model.EffectRoot.Children[0];
            var style = model.StyleRoot.Children[0];
            SelectCategory(dialog, model.EffectRoot);
            UiTestActions.Click(dialog, Checkbox(dialog, effect));
            var combo = UiTestActions.Find<ComboBox>(dialog, "EffectLibraryExportDialogFormat");
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            Pump(dialog);
            var selected = Assert.IsType<EffectLibraryExportFormatChoice>(combo.SelectedItem);
            Assert.Equal(EffectLibraryExportFormat.SOURCE, selected.Format);
            Search(dialog, "GLOW-SCRIPT");
            Assert.Same(selected, combo.SelectedItem);
            Search(dialog, string.Empty);
            Assert.All(model.Roots.SelectMany(root => root.Children), node => Assert.NotNull(node.Effect));
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.PACKAGE);
            Pump(dialog);
            SelectCategory(dialog, model.StyleRoot);
            UiTestActions.Click(dialog, Checkbox(dialog, style));
            Assert.Equal(EffectLibraryExportFormat.PACKAGE, Assert.IsType<EffectLibraryExportFormatChoice>(combo.SelectedItem).Format);
            Assert.Equal(EffectLibraryExportFormat.PACKAGE, model.SelectedFormat);
            Assert.DoesNotContain(combo.Items.OfType<EffectLibraryExportFormatChoice>(), choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            UiTestActions.Click(dialog, Checkbox(dialog, style));
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            Pump(dialog);
            Assert.Equal(EffectLibraryExportFormat.SOURCE, Assert.IsType<EffectLibraryExportFormatChoice>(combo.SelectedItem).Format);
            Search(dialog, "missing");
            Assert.Equal(EffectLibraryExportFormat.SOURCE, Assert.IsType<EffectLibraryExportFormatChoice>(combo.SelectedItem).Format);
            Assert.Equal(1, model.SelectedCount);
            Assert.Equal(1, model.HiddenSelectedCount);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>The dropdown menu is used for priority selection. Holding down this key will not cause the dialog box to close automatically.</summary>
    [AvaloniaFact]
    public async Task EscapeClosesTheActualFormatPopupAndRetainsTheDialogUntilAFreshPress()
    {
        using var environment = new UiTestEnvironment();
        await using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            var answer = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var combo = UiTestActions.Find<ComboBox>(dialog, "EffectLibraryExportDialogFormat");
            var selected = combo.SelectedItem;
            var point = combo.TranslatePoint(new(combo.Bounds.Width / 2, combo.Bounds.Height / 2), dialog)!.Value;
            dialog.MouseDown(point, MouseButton.Left);
            dialog.MouseUp(point, MouseButton.Left);
            Pump(dialog);
            Assert.True(combo.IsDropDownOpen);
            Assert.True(combo.Focus());
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Pump(dialog);
            Assert.False(combo.IsDropDownOpen);
            Assert.True(dialog.IsVisible);
            Assert.False(answer.IsCompleted);
            Assert.Same(selected, combo.SelectedItem);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.True(dialog.IsVisible);
            dialog.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.False(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
            await dialog.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>Standard search TextBox retains the text keys and IME is used for candidate confirmation; Enter is used to start the export without any surprises.</summary>
    [AvaloniaFact]
    public void SearchPreservesTextSpaceAndImeCandidateKeysWithoutExporting()
    {
        using var environment = new UiTestEnvironment();
        var calls = 0;
        using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) =>
        {
            calls++;
            return Task.FromResult(false);
        });
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            UiTestActions.Click(dialog, Checkbox(dialog, model.StyleRoot.Children[0]));
            var input = UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch");
            Assert.True(input.Focus());
            dialog.KeyTextInput("字幕");
            dialog.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            dialog.KeyTextInput(" ");
            dialog.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.Equal("字幕 ", input.Text);
            Assert.Equal(input.Text, model.SearchText);
            var presenter = Assert.Single(input.GetVisualDescendants().OfType<TextPresenter>());
            presenter.PreeditText = "候选文字";
            UiTestActions.Press(dialog, Key.Enter);
            UiTestActions.Press(dialog, Key.Escape);
            Assert.True(dialog.IsVisible);
            Assert.Equal(0, calls);
            presenter.PreeditText = null;
            UiTestActions.Press(dialog, Key.Enter);
            Assert.Equal(0, calls);
            Assert.True(dialog.IsVisible);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>Both the attempts to cancel the operation and failure to write the file remain in the dialog box. Only when the attempt is successful will the value "true" be returned.</summary>
    [AvaloniaFact]
    public async Task CancelledPickerAndFailedWriteKeepTheModalOpenUntilRetrySucceeds()
    {
        using var environment = new UiTestEnvironment();
        var attempts = 0;
        await using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) =>
        {
            attempts++;
            return attempts switch
            {
                1 => Task.FromResult(false),
                2 => Task.FromException<bool>(new IOException("Write destination unavailable 中文")),
                _ => Task.FromResult(true)
            };
        });
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            var answer = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            UiTestActions.Click(dialog, Checkbox(dialog, model.StyleRoot.Children[0]));
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            await dialog.Completion;
            Assert.True(dialog.IsVisible);
            Assert.False(answer.IsCompleted);
            Assert.Equal(1, model.SelectedCount);
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            var error = await UiTestActions.WaitForMessageBoxAsync(dialog, dialog.Completion);
            Assert.Contains("Write destination unavailable 中文", UiTestActions.Find<SelectableTextBlock>(error, "MessageBoxDetail").Text, StringComparison.Ordinal);
            UiTestActions.Click(error, "MessageBoxOkButton");
            await dialog.Completion;
            Pump(dialog);
            Assert.True(dialog.IsVisible);
            Assert.Equal(1, model.SelectedCount);
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            Assert.True(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
            await dialog.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            await dialog.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(model.WasExported);
            Assert.False(dialog.IsVisible);
            Assert.Empty(owner.OwnedWindows);
            Assert.Equal(3, attempts);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>When attempting to cancel a currently ongoing operation, return false and wait for the callback to complete the cleanup process.</summary>
    [AvaloniaFact]
    public async Task ClosingCancelsPendingExportAndWaitsForCleanupWithoutAcceptingLateSuccess()
    {
        using var environment = new UiTestEnvironment();
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken observed = default;
        await using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, token) =>
        {
            observed = token;
            return result.Task;
        });
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            var answer = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            SelectCategory(dialog, model.EffectRoot);
            UiTestActions.Click(dialog, Checkbox(dialog, model.EffectRoot.Children[0]));
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            Assert.True(model.IsBusy);
            Assert.False(UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportItems").IsEffectivelyEnabled);
            UiTestActions.Click(dialog, "EffectLibraryExportCancel");
            Assert.False(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(observed.IsCancellationRequested);
            Assert.False(dialog.DisposalCompletion.IsCompleted);
            result.TrySetResult(true);
            await dialog.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            await dialog.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(model.WasExported);
            Assert.False(model.HasError);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            result.TrySetResult(false);
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>The system supports dynamic switching between three languages, while maintaining the ability to search, select items, and keep the original source code format. Independent title bars and format labels are also updated simultaneously.</summary>
    [AvaloniaTheory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    public void LanguageChangesPreserveSelectionsAndUpdateStandaloneChromeAndFormatLabels(string language)
    {
        using var environment = new UiTestEnvironment();
        using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            SelectCategory(dialog, model.EffectRoot);
            UiTestActions.Click(dialog, Checkbox(dialog, model.EffectRoot.Children[0]));
            var combo = UiTestActions.Find<ComboBox>(dialog, "EffectLibraryExportDialogFormat");
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            Search(dialog, "glow-script");
            var selected = combo.SelectedItem;
            Localization.SetLanguage(language);
            Pump(dialog);
            Assert.Equal(Localization.Get("EffectLibrary.ExportDialogTitle"), dialog.Title);
            Assert.Equal(dialog.Title, UiTestActions.Find<WindowTitleBar>(dialog, "EffectLibraryExportTitleBar").Title);
            Assert.Equal(Localization.Get("EffectLibrary.ExportSearch"), UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch").PlaceholderText);
            foreach (var (name, key) in new[]
            {
                ("EffectLibraryExportSelectAll", "EffectLibrary.ExportSelectAllCategories"),
                ("EffectLibraryExportSelectNone", "EffectLibrary.ExportClearAllCategories"),
                ("EffectLibraryExportClearSearch", "EffectLibrary.ExportClearSearch")
            })
            {
                var button = UiTestActions.Find<Button>(dialog, name);
                Assert.Equal(Localization.Get(key), ToolTip.GetTip(button));
                Assert.Equal(Localization.Get(key), Avalonia.Automation.AutomationProperties.GetName(button));
            }
            Assert.Same(selected, combo.SelectedItem);
            Assert.Equal(Localization.Get("EffectLibrary.ExportSource"), Assert.IsType<EffectLibraryExportFormatChoice>(combo.SelectedItem).Text);
            Assert.Equal("glow-script", model.SearchText);
            Assert.Equal(1, model.SelectedCount);
            Assert.Same(model.EffectRoot, UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories").SelectedItem);
            var header = Checkbox(dialog, model.EffectRoot);
            Assert.True(header.IsChecked);
            Assert.Equal(model.EffectRoot.Name, UiTestActions.Find<TextBlock>(header, "EffectLibraryExportName").Text);
            Assert.Equal(model.EffectRoot.Details, UiTestActions.Find<TextBlock>(header, "EffectLibraryExportDetails").Text);
            Assert.Null(dialog.FindControl<TextBlock>("EffectLibraryExportSelectionSummary"));
            dialog.CloseImmediately();
            var changed = 0;
            model.PropertyChanged += (_, _) => changed++;
            Localization.SetLanguage("en-US");
            Assert.Equal(0, changed);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>The minimum size, source code format, and search options are still available within the window. For complete error details, you can scroll down to view them.</summary>
    [AvaloniaTheory]
    [InlineData("en-US", 600)]
    [InlineData("zh-CN", 600)]
    [InlineData("ja-JP", 600)]
    [InlineData("en-US", 900)]
    public async Task MinimumSizeKeepsSearchAndActionsAccessibleWithSourceFormatAndALongError(string language, double width)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var reason = string.Join('\n', Enumerable.Repeat("Destination unavailable 字幕测试 ABC 123 " + new string('x', 80), 80));
        await using var model = new EffectLibraryExportDialogViewModel(Snapshot(), (_, _) => Task.FromException<bool>(new IOException(reason)));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model) { Width = width, Height = 680, RequestedThemeVariant = ThemeVariant.Dark };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            Assert.True(dialog.CanResize);
            Assert.Equal(WindowStartupLocation.CenterOwner, dialog.WindowStartupLocation);
            SelectCategory(dialog, model.EffectRoot);
            UiTestActions.Click(dialog, Checkbox(dialog, model.EffectRoot.Children[0]));
            var combo = UiTestActions.Find<ComboBox>(dialog, "EffectLibraryExportDialogFormat");
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            var error = await UiTestActions.WaitForMessageBoxAsync(dialog, dialog.Completion);
            var detail = UiTestActions.Find<SelectableTextBlock>(error, "MessageBoxDetail");
            Assert.Contains(reason, detail.Text, StringComparison.Ordinal);
            var scroll = UiTestActions.Find<ScrollViewer>(error, "MessageBoxScroll");
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new(0, scroll.Extent.Height);
            Pump(error);
            Assert.True(scroll.Offset.Y > 0);
            UiTestActions.Click(error, "MessageBoxOkButton");
            await dialog.Completion;
            Pump(dialog);
            Control[] controls =
            [
                UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch"),
                UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories"),
                UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportItems"),
                UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelectAll"),
                UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelectNone"),
                combo,
                UiTestActions.Find<Button>(dialog, "EffectLibraryExportCancel"),
                UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected")
            ];
            var bounds = controls.Select(control => BoundsIn(control, dialog)).ToArray();
            for (var index = 0; index < controls.Length; index++)
            {
                Assert.True(controls[index].IsEffectivelyVisible);
                Assert.True(bounds[index].Width > 0 && bounds[index].Height > 0);
                Assert.True(new Rect(dialog.ClientSize).Contains(bounds[index]), $"{language}/{width}: {controls[index].Name} escaped {dialog.ClientSize}: {bounds[index]}.");
                for (var previous = 0; previous < index; previous++)
                {
                    Assert.False(bounds[index].Intersects(bounds[previous]), $"{language}/{width}: {controls[index].Name} overlaps {controls[previous].Name}.");
                }
            }
            UiTestActions.Click(dialog, "EffectLibraryExportCancel");
            await dialog.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(dialog.IsVisible);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>Long multilingual names fit in the materials pane and remain available in tooltips and automation labels.</summary>
    [AvaloniaFact]
    public void LongMaterialNamesFitTheCurrentCategoryAtMinimumWidthAndRetainTheirFullLabels()
    {
        using var environment = new UiTestEnvironment();
        var snapshot = Snapshot();
        var styleName = "字幕 ABC 123 " + new string('样', 200);
        var effectName = "Script ABC 中文 " + new string('x', 400);
        snapshot = snapshot with
        {
            Styles = snapshot.Styles with { Presets = snapshot.Styles.Presets.SetItem(0, snapshot.Styles.Presets[0] with { Name = styleName }) },
            Effects = snapshot.Effects with { Presets = snapshot.Effects.Presets.SetItem(0, snapshot.Effects.Presets[0] with { Name = effectName }) }
        };
        using var model = new EffectLibraryExportDialogViewModel(snapshot, (_, _) => Task.FromResult(false));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model) { Width = 600, Height = 680 };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var items = UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportItems");
            foreach (var root in new[] { model.StyleRoot, model.EffectRoot })
            {
                SelectCategory(dialog, root);
                var node = root.Children[0];
                var checkbox = Checkbox(dialog, node);
                checkbox.BringIntoView();
                Pump(dialog);
                var bounds = BoundsIn(checkbox, items);
                Assert.True(bounds.Width > 0 && bounds.Height > 0);
                Assert.InRange(bounds.Height, 1, 60);
                Assert.True(new Rect(items.Bounds.Size).Contains(bounds), $"Long-name checkbox escaped list bounds: {bounds} / {items.Bounds}.");
                Assert.Equal(node.Name, ToolTip.GetTip(checkbox));
                Assert.Equal(node.Name, Avalonia.Automation.AutomationProperties.GetName(checkbox));
                var label = UiTestActions.Find<TextBlock>(checkbox, "EffectLibraryExportName");
                Assert.Equal(node.Name, label.Text);
                Assert.Single(label.TextLayout.TextLines);
                Assert.True(label.Bounds.Width > 0);
                Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1);
                Assert.True(BoundsIn(checkbox, dialog).Right <= dialog.ClientSize.Width);
            }
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    /// <summary>Empty snapshots cannot be exported or selected. When Escape is used, the value returns false, and all custom windows are closed.</summary>
    [AvaloniaFact]
    public async Task EmptyPersonalLibraryOnlyOffersScriptsAfterSwitchingToSourceAndEscapeClosesTheDialog()
    {
        using var environment = new UiTestEnvironment();
        await using var model = new EffectLibraryExportDialogViewModel(new(), (_, _) => Task.FromResult(true));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model);
        try
        {
            owner.Show();
            var answer = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            Assert.False(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelectAll").IsEffectivelyEnabled);
            Assert.False(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelectNone").IsEffectivelyEnabled);
            Assert.False(Checkbox(dialog, model.StyleRoot).IsEffectivelyEnabled);
            SelectCategory(dialog, model.EffectRoot);
            Assert.False(Checkbox(dialog, model.EffectRoot).IsEffectivelyEnabled);

            var combo = UiTestActions.Find<ComboBox>(dialog, "EffectLibraryExportDialogFormat");
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.SOURCE);
            Pump(dialog);
            Search(dialog, "fade-in");
            var builtin = Assert.Single(model.Roots.SelectMany(root => root.Children), node => node.DslId == "fade-in");
            Assert.Same(model.Roots[1], model.CurrentRoot);
            UiTestActions.Click(dialog, Checkbox(dialog, builtin));
            Assert.True(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected").IsEffectivelyEnabled);
            combo.SelectedItem = combo.Items.OfType<EffectLibraryExportFormatChoice>().Single(choice => choice.Format == EffectLibraryExportFormat.INDEPENDENT);
            Pump(dialog);
            Assert.False(UiTestActions.Find<Button>(dialog, "EffectLibraryExportSelected").IsEffectivelyEnabled);

            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.False(await answer.WaitAsync(TimeSpan.FromSeconds(5)));
            await dialog.DisposalCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task VoiceExportSelectsOneVersionAndKeepsHiddenSamplesDuringSearchAndLanguageChanges()
    {
        using var environment = new UiTestEnvironment();
        var path = Path.Combine(environment.DirectoryPath, "solo.wav");
        SpeakerWaveFile.Write(path, new float[SpeakerWaveFile.SAMPLE_RATE * 4]);
        var clip = new SpeakerVoiceClip([.. File.ReadAllBytes(path)], DateTimeOffset.UtcNow, new(SpeakerVoiceOriginKind.FILE, "solo.wav"));
        var role = SpeakerVoiceLibraryService.CreateRole("Alpha");
        var compatibility = new SpeakerVoiceModelCompatibility("sample", new string('b', 64), 2);
        var first = SpeakerVoiceModel.Create(role.Id, 1, compatibility, [clip], [[1, 0]]);
        var second = SpeakerVoiceModel.Create(role.Id, 2, compatibility, [clip], [[0, 1]]);
        var voice = new SpeakerVoiceProfile(role, [clip]) { Models = [first, second], ActiveModelId = first.Id, LastModelVersion = 2 };
        EffectLibraryExportRequest? captured = null;
        await using var model = new EffectLibraryExportDialogViewModel(new() { Voices = [voice] }, (request, _) =>
        {
            captured = request;
            return Task.FromResult(false);
        }, selection: new(role.Id, null, second.Id));
        var owner = new Window();
        var dialog = new EffectLibraryExportDialog(model) { Width = 600, Height = 680 };
        try
        {
            owner.Show();
            _ = dialog.ShowDialog<bool>(owner);
            Pump(dialog);
            var voices = model.Roots[2];
            var character = Assert.Single(voices.Children);
            var samples = character.Children[0];
            var versions = character.Children[1];
            Assert.Same(voices, model.CurrentRoot);
            Assert.True(character.IsExpanded);
            Assert.True(versions.IsExpanded);
            Assert.Null(Checkbox(dialog, character).IsChecked);
            Assert.Null(Checkbox(dialog, versions).IsChecked);
            Assert.True(Checkbox(dialog, versions.Children.Single(item => item.Model == second)).IsChecked);
            UiTestActions.Click(dialog, Checkbox(dialog, samples));
            Search(dialog, "v2");
            Assert.True(Checkbox(dialog, voices).IsChecked);
            Assert.Equal(1, model.HiddenSelectedCount);
            foreach (var language in new[] { "ja-JP", "en-US", "zh-CN" })
            {
                Localization.SetLanguage(language);
                dialog.RequestedThemeVariant = language == "en-US" ? ThemeVariant.Dark : ThemeVariant.Light;
                Pump(dialog);
                Assert.True(Checkbox(dialog, versions).IsChecked);
                Assert.Equal(Localization.Get("EffectLibrary.VoiceModelsTab"), versions.Name);
            }
            UiTestActions.Click(dialog, "EffectLibraryExportSelected");
            await model.Completion;
            var exported = Assert.Single(captured!.Voices);
            Assert.Equal(second.Id, Assert.Single(exported.Models).Id);
            Assert.Equal(clip.Sha256, Assert.Single(exported.Samples).Sha256);
            Assert.Null(exported.ActiveModelId);
        }
        finally
        {
            dialog.CloseImmediately();
            owner.Close();
        }
    }

    private static EffectLibrarySnapshot Snapshot()
    {
        return new()
        {
            Revision = Guid.NewGuid(),
            Styles = new() { Presets = [new(Guid.NewGuid(), "字幕 Bright", new()), new(Guid.NewGuid(), "Compact", new())] },
            Effects = new()
            {
                Presets =
                [
                    new(Guid.NewGuid(), "Motion Display", BuiltinEffectScripts.Get("fade-in").Source.Replace("fade-in", "glow-script", StringComparison.Ordinal)),
                    new(Guid.NewGuid(), "Soft Exit", BuiltinEffectScripts.Get("fade-out").Source.Replace("fade-out", "exit-script", StringComparison.Ordinal))
                ]
            }
        };
    }

    private static void SelectCategory(EffectLibraryExportDialog dialog, EffectLibraryExportNode root)
    {
        var categories = UiTestActions.Find<ListBox>(dialog, "EffectLibraryExportCategories");
        var item = Assert.IsAssignableFrom<ListBoxItem>(categories.ContainerFromItem(root));
        var point = BoundsIn(item, dialog).Center;
        dialog.MouseDown(point, MouseButton.Left);
        dialog.MouseUp(point, MouseButton.Left);
        Pump(dialog);
        Assert.Same(root, categories.SelectedItem);
        Assert.Same(root, Assert.IsType<EffectLibraryExportDialogViewModel>(dialog.DataContext).CurrentRoot);
    }

    private static CheckBox Checkbox(EffectLibraryExportDialog dialog, EffectLibraryExportNode node)
    {
        Pump(dialog);
        return Assert.Single(dialog.GetVisualDescendants().OfType<CheckBox>(),
            control => control.IsEffectivelyVisible && ReferenceEquals(control.DataContext, node));
    }

    private static void Search(EffectLibraryExportDialog dialog, string text)
    {
        var input = UiTestActions.Find<TextBox>(dialog, "EffectLibraryExportSearch");
        Assert.True(input.Focus());
        input.SelectAll();
        UiTestActions.Press(dialog, Key.Back);
        if (text.Length > 0)
        {
            dialog.KeyTextInput(text);
        }
        Pump(dialog);
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static Rect BoundsIn(Control control, Visual root)
    {
        return new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);
    }
}
