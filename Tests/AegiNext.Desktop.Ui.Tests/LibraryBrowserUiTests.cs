using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Desktop.EffectLibrary;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Styling;
using AegiNext.Desktop.Windowing;
using AegiNext.Export.Presets;
using Avalonia;
using Avalonia.Controls.Presenters;
using Avalonia.Styling;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class LibraryBrowserUiTests
{
    [AvaloniaFact]
    public async Task SplitterHighlightsOnlyTheCenterAndDragsFromItsOuterEdge()
    {
        using var environment = new UiTestEnvironment();
        var window = new EffectLibraryWindow { Width = 940, Height = 620 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var list = UiTestActions.Find<ListBox>(window, "StyleList");
            var browser = list.GetVisualAncestors().OfType<LibraryBrowser>().Single();
            var splitter = window.GetVisualDescendants().OfType<GridSplitter>().Single(control => control.IsEffectivelyVisible);
            var start = splitter.TranslatePoint(new Point(1, splitter.Bounds.Height / 2), window)!.Value;
            var initial = browser.Bounds.Width;
            window.MouseMove(start);
            Dispatcher.UIThread.RunJobs();
            var line = UiTestActions.Find<Border>(splitter, "SplitterIndicator");
            Assert.Equal(12, splitter.Bounds.Width);
            Assert.Equal(2, line.Bounds.Width);
            Assert.Equal(5, line.TranslatePoint(default, splitter)!.Value.X);
            Assert.True(Assert.IsAssignableFrom<ISolidColorBrush>(line.Background).Color.A > 0);
            var end = start + new Vector(32, 0);
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left);
            window.UpdateLayout();
            Assert.InRange(browser.Bounds.Width - initial, 31, 33);
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaTheory]
    [InlineData("ja-JP", 0, 138)]
    [InlineData("ja-JP", 72, 0)]
    [InlineData("en-US", 72, 0)]
    [InlineData("zh-CN", 72, 0)]
    [InlineData("zh-CN", 0, 138)]
    public async Task TitleBarTabsLeaveRoomForDraggingAndEditorScrollBarsCanShrink(string language, int left, int right)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var window = new EffectLibraryWindow(new WorkbenchPreferences { Language = language }) { Width = 940, Height = 620 };
        try
        {
            window.UpdateStyles([new SubtitleStylePreset(Guid.NewGuid(), "Example", new())]);
            window.ViewModel.ExportPresets.UpdatePresets([new VideoExportPreset(Guid.NewGuid(), "Example", new())]);
            window.Show();
            var bar = window.TitleBar;
            bar.CaptionInsets = new(left, 0, right, 0);
            var navigation = UiTestActions.Find<ListBox>(window, "Navigation");
            var title = UiTestActions.Find<TextBlock>(bar, "TitleText");
            Assert.Contains(bar, navigation.GetVisualAncestors());
            var actions = UiTestActions.Find<StackPanel>(bar, "StyleLibraryToolbar");
            var labels = navigation.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Equal(5, labels.Length);
            foreach (var width in new[] { 1800, 940, 1800, 940 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var titleStart = title.TranslatePoint(default, window)!.Value.X;
                var first = navigation.TranslatePoint(default, window)!.Value.X;
                var last = navigation.TranslatePoint(new Point(navigation.Bounds.Width, 0), window)!.Value.X;
                var actionsStart = actions.TranslatePoint(default, window)!.Value.X;
                var titleEnd = titleStart + title.TextLayout.Width;
                Assert.True(titleStart >= left);
                Assert.True(titleEnd < first);
                Assert.True(last < actionsStart);
                Assert.InRange(window.ClientSize.Width - right - actionsStart - actions.Bounds.Width, 0, 12);
                Assert.True(bar.IsDragRegion(new Point((last + actionsStart) / 2, 20)));
                Assert.False(bar.IsDragRegion(new Point(actionsStart + 10, 20)));
                if (width == 1800 || language == "zh-CN" && left > 0)
                {
                    Assert.True(labels.All(label => label.IsEffectivelyVisible),
                        $"Window {window.ClientSize.Width}, tabs {first}–{last}, actions {actionsStart}, title {titleEnd}, {navigation.Classes}");
                    Assert.True(Math.Abs((first + last - window.ClientSize.Width) / 2) <= 1,
                        $"Window {window.ClientSize.Width}, tabs {first}–{last}, actions {actionsStart}, title {titleEnd}, {navigation.Classes}");
                }
                else
                {
                    Assert.All(labels, label => Assert.False(label.IsEffectivelyVisible));
                    Assert.InRange(first - titleEnd, 10, 15);
                }
            }
            if (language == "zh-CN" && left > 0)
            {
                foreach (var target in new[] { "ja-JP", "en-US", "zh-CN" })
                {
                    Localization.SetLanguage(target);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.All(labels, label => Assert.Equal(target == "zh-CN", label.IsEffectivelyVisible));
                    Assert.Equal(EffectLibraryPage.STYLES, window.CurrentPage);
                    var wrap = UiTestActions.Find<ComboBox>(window, "WrapModeInput");
                    Assert.Contains(wrap.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.IsEffectivelyVisible && text.Text == Localization.Get("Workbench.WrapGrapheme"));
                    Assert.False(window.ViewModel.Styles.IsDirty);
                }
            }
            var editor = UiTestActions.Find<StackPanel>(window, "StyleEditor");
            var scroll = editor.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.True(scroll.AllowAutoHide);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            foreach (var item in navigation.Items.Cast<ListBoxItem>())
            {
                var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
                Assert.InRange(point.Y, 0, bar.Bounds.Height);
                Assert.False(bar.IsDragRegion(point));
                var icon = Assert.Single(item.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>());
                Assert.True(icon.IsEffectivelyVisible && icon.Bounds.Width > 0);
                Assert.False(string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(item)));
                Assert.Equal(Avalonia.Automation.AutomationProperties.GetName(item), ToolTip.GetTip(item));
                var page = Assert.IsType<EffectLibraryPage>(item.DataContext);
                UiTestActions.SelectEffectLibraryPage(window, page);
                await window.ViewModel.NavigationCompletion;
                Assert.Equal(page, window.CurrentPage);
                if (page == EffectLibraryPage.EXPORT_PRESETS)
                {
                    var capture = UiTestActions.Find<Button>(window, "CaptureExportSettingsButton");
                    var label = Assert.Single(capture.GetVisualDescendants().OfType<TextBlock>());
                    Assert.True(label.IsEffectivelyVisible);
                    Assert.Equal(Localization.Get("Settings.CaptureExportSettings"), label.Text);
                    Assert.True(label.TextLayout.Width <= label.Bounds.Width + 1);
                    var name = UiTestActions.Find<TextBox>(window, "ExportPresetNameInput");
                    var presetScroll = name.GetVisualAncestors().OfType<ScrollViewer>().First();
                    Assert.True(presetScroll.AllowAutoHide);
                    Assert.True(presetScroll.Extent.Height > presetScroll.Viewport.Height);
                    var rightEdge = name.TranslatePoint(new Point(name.Bounds.Width, 0), presetScroll)!.Value.X;
                    Assert.True(rightEdge <= presetScroll.Bounds.Width - 16);
                }
            }
            Assert.True(UiTestActions.Find<ScrollViewer>(window, "EffectPreviewScrollViewer").AllowAutoHide);
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaTheory]
    [InlineData("zh-CN", 1100, EffectLibraryPage.STYLES)]
    [InlineData("en-US", 1280, EffectLibraryPage.STYLES)]
    [InlineData("ja-JP", 1280, EffectLibraryPage.TRANSFER)]
    public async Task WindowsTitleBarTabsKeepTheirPositionAndLabelsWhenSwitchingPages(
        string language, int width, EffectLibraryPage initialPage)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var window = new EffectLibraryWindow { Width = width };
        using var chrome = new WindowsWindowChrome(window, window.TitleBar);
        try
        {
            window.SelectPage(initialPage);
            window.Show();
            var navigation = UiTestActions.Find<ListBox>(window, "Navigation");
            var labels = navigation.GetVisualDescendants().OfType<TextBlock>().ToArray();
            Assert.Equal(5, labels.Length);
            EffectLibraryPage[] pages =
            [
                EffectLibraryPage.EFFECTS, EffectLibraryPage.STYLES, EffectLibraryPage.VOICES,
                EffectLibraryPage.EXPORT_PRESETS, EffectLibraryPage.TRANSFER, EffectLibraryPage.STYLES
            ];
            foreach (var (targetLanguage, targetWidth, expanded) in new[]
                     {
                         (language, width, false), (language, 1800, true), (language, width, false), ("zh-CN", 1280, true)
                     })
            {
                Localization.SetLanguage(targetLanguage);
                window.Width = targetWidth;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var bounds = new Rect(navigation.TranslatePoint(default, window)!.Value, navigation.Bounds.Size);
                var targets = navigation.Items.Cast<ListBoxItem>().ToDictionary(
                    item => Assert.IsType<EffectLibraryPage>(item.DataContext),
                    item => item.TranslatePoint(new Rect(item.Bounds.Size).Center, window)!.Value);
                Assert.All(labels, label => Assert.Equal(expanded, label.IsEffectivelyVisible));
                foreach (var page in pages)
                {
                    var point = targets[page];
                    window.MouseMove(point);
                    window.MouseDown(point, MouseButton.Left);
                    window.MouseUp(point, MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    await window.ViewModel.NavigationCompletion;
                    window.UpdateLayout();
                    Assert.Equal(page, window.CurrentPage);
                    Assert.Equal(bounds, new Rect(navigation.TranslatePoint(default, window)!.Value, navigation.Bounds.Size));
                    Assert.All(labels, label => Assert.Equal(expanded, label.IsEffectivelyVisible));
                    if (page == EffectLibraryPage.TRANSFER)
                    {
                        var right = window.ClientSize.Width - window.TitleBar.CaptionInsets.Right;
                        Assert.True(window.TitleBar.IsDragRegion(new(right - 20, window.TitleBar.Bounds.Height / 2)));
                    }
                }
            }
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditingScriptKeepsIdleBorderAndBackground(bool dark)
    {
        using var environment = new UiTestEnvironment();
        var window = new EffectLibraryWindow { RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        try
        {
            window.UpdateEffects([new EffectScriptPreset(Guid.NewGuid(), "Example", BuiltinEffectScripts.Get("fade-in").Source)]);
            window.SelectPage(EffectLibraryPage.EFFECTS);
            window.Show();
            var input = UiTestActions.Find<TextBox>(window, "ScriptTextInput");
            var frame = input.GetVisualDescendants().OfType<Border>().First(border => ReferenceEquals(border.TemplatedParent, input));
            var fill = Assert.IsAssignableFrom<ISolidColorBrush>(frame.Background).Color;
            var stroke = Assert.IsAssignableFrom<ISolidColorBrush>(frame.BorderBrush).Color;
            var thickness = frame.BorderThickness;
            var target = input.TranslatePoint(new Point(68, 23), window)!.Value;
            window.MouseMove(target);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(fill, Assert.IsAssignableFrom<ISolidColorBrush>(frame.Background).Color);
            Assert.Equal(stroke, Assert.IsAssignableFrom<ISolidColorBrush>(frame.BorderBrush).Color);
            window.MouseDown(target, MouseButton.Left);
            window.MouseUp(target, MouseButton.Left);
            window.KeyTextInput("a");
            window.MouseMove(default);
            Dispatcher.UIThread.RunJobs();
            Assert.True(input.IsFocused);
            Assert.True(window.ViewModel.Effects.IsDirty);
            Assert.Equal(fill, Assert.IsAssignableFrom<ISolidColorBrush>(frame.Background).Color);
            Assert.Equal(stroke, Assert.IsAssignableFrom<ISolidColorBrush>(frame.BorderBrush).Color);
            Assert.Equal(thickness, frame.BorderThickness);
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaTheory]
    [InlineData(EffectLibraryPage.STYLES, "StyleList", "StyleNameInput")]
    [InlineData(EffectLibraryPage.EFFECTS, "EffectScriptList", "EffectScriptNameInput")]
    [InlineData(EffectLibraryPage.VOICES, "VoiceRoles", "VoiceRoleActions")]
    [InlineData(EffectLibraryPage.EXPORT_PRESETS, "ExportPresetList", "ExportPresetNameInput")]
    public async Task HandleDragAndKeyboardMovePersistOnlyOnDropAndPreserveDraft(
        EffectLibraryPage page, string listName, string editorName)
    {
        using var environment = new UiTestEnvironment();
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        for (var index = 0; index < ids.Length; index++)
        {
            var id = ids[index];
            var name = $"Item {index}";
            switch (page)
            {
                case EffectLibraryPage.STYLES:
                    await context.RunStyleOperationAsync(() => context.StyleLibrary.UpsertAsync(new SubtitleStylePreset(id, name, new())));
                    break;
                case EffectLibraryPage.EFFECTS:
                    var script = BuiltinEffectScripts.Get("fade-in").Source.Replace("fade-in", $"item-{index}", StringComparison.Ordinal);
                    await context.RunEffectOperationAsync(() => context.EffectScriptLibrary.UpsertAsync(new(id, name, script)));
                    break;
                case EffectLibraryPage.VOICES:
                    await context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.CreateVoiceAsync(new() { Id = id, Name = name }));
                    break;
                case EffectLibraryPage.EXPORT_PRESETS:
                    await context.RunExportPresetOperationAsync(() => context.ExportPresetLibrary.UpsertAsync(new(id, name, new())));
                    break;
            }
        }

        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => new StartupTestDialogService());
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: page);
            var window = coordinator.Window!;
            window.Width = 940;
            window.Height = 620;
            var model = window.ViewModel;
            var list = UiTestActions.Find<ListBox>(window, listName);
            var browser = list.GetVisualAncestors().OfType<LibraryBrowser>().Single();
            var line = UiTestActions.Find<Border>(browser, "InsertionLine");
            Assert.Equal(3, list.ItemCount);
            Assert.InRange(browser.Bounds.Width, 219, 221);
            var surface = browser.Children.OfType<Border>().Single(child => child.Classes.Contains("card")).Background;
            Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(surface).Color, Assert.IsAssignableFrom<ISolidColorBrush>(list.Background).Color);

            if (page == EffectLibraryPage.STYLES)
            {
                model.Styles.Name = "Pending name";
            }
            if (page == EffectLibraryPage.EXPORT_PRESETS)
            {
                model.ExportPresets.QualityText = "1e-";
            }
            if (page == EffectLibraryPage.EFFECTS)
            {
                model.Effects.Source = "incomplete";
            }

            var disabledControls = new List<string?>();
            foreach (var control in new[] { list, UiTestActions.Find<Control>(window, editorName) })
            {
                Assert.True(control.IsEffectivelyEnabled);
                control.PropertyChanged += (_, change) =>
                {
                    if (change.Property == InputElement.IsEffectivelyEnabledProperty && !control.IsEffectivelyEnabled)
                    {
                        disabledControls.Add(control.Name);
                    }
                };
            }

            var before = context.EffectLibrary.Snapshot;
            var from = Handle(window, list, 0);
            var to = Handle(window, list, 2) + new Vector(0, 9);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            Assert.True(line.IsVisible);
            Assert.Same(before, context.EffectLibrary.Snapshot);
            UiTestActions.Press(window, Key.Escape);
            window.MouseUp(to, MouseButton.Left);
            Assert.False(line.IsVisible);
            Assert.Same(before, context.EffectLibrary.Snapshot);

            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            await model.OrderCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal([ids[1], ids[2], ids[0]], ReadIds(context.EffectLibrary.Snapshot, page));
            Assert.Empty(disabledControls);
            Assert.Equal(2, list.SelectedIndex);
            Assert.False(line.IsVisible);
            browser.MoveUpCommand.Execute(null);
            await model.OrderCompletion.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal([ids[1], ids[0], ids[2]], ReadIds(context.EffectLibrary.Snapshot, page));
            Assert.Empty(disabledControls);
            switch (page)
            {
                case EffectLibraryPage.STYLES:
                    Assert.Equal("Pending name", model.Styles.Name);
                    break;
                case EffectLibraryPage.EXPORT_PRESETS:
                    Assert.Equal("1e-", model.ExportPresets.QualityText);
                    break;
                case EffectLibraryPage.EFFECTS:
                    Assert.Equal("incomplete", model.Effects.Source);
                    break;
            }

            var search = UiTestActions.Find<TextBox>(browser, "ResourceSearch");
            search.Text = "Item 0";
            window.UpdateLayout();
            Assert.Equal(1, list.ItemCount);
            Assert.False(browser.MoveUpCommand.CanExecute(null));
            Assert.False(browser.MoveDownCommand.CanExecute(null));
            search.Text = "no matches";
            Assert.True(UiTestActions.Find<TextBlock>(browser, "NoMatchesLabel").IsVisible);
            search.Text = string.Empty;
            Assert.Equal(3, list.ItemCount);
            Assert.Equal(1, list.SelectedIndex);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task RevisionMonitorLoadsRepairedLibraryWithoutDisablingEditors()
    {
        using var environment = new UiTestEnvironment();
        var paths = new PersonalLibraryPaths(environment.DirectoryPath);
        using var external = new EffectLibraryRepository(paths.EffectLibraryDirectory);
        var style = new SubtitleStylePreset(Guid.NewGuid(), "External", new());
        await external.UpdateStylesAsync(styles => styles with { Presets = [style] });
        var token = TestContext.Current.CancellationToken;
        var manifest = await File.ReadAllBytesAsync(external.ManifestPath, token);
        await File.WriteAllTextAsync(external.ManifestPath, "{broken", token);
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => new StartupTestDialogService());
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner);
            var model = coordinator.Window!.ViewModel;
            Assert.NotNull(context.EffectLibraryLoadError);
            Assert.Equal(context.EffectLibraryLoadError.Message, model.InlineError);
            var busyChanges = 0;
            context.BusyChanged += (_, _) => busyChanges++;

            await File.WriteAllBytesAsync(external.ManifestPath, manifest, token);
            using var monitor = new EffectLibraryRevisionMonitor(context);
            Dispatcher.UIThread.RunJobs();
            await context.Completion.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(style.Id, model.Styles.SelectedStyle?.Id);
            Assert.Null(context.EffectLibraryLoadError);
            Assert.Null(model.InlineError);
            Assert.Equal(0, busyChanges);
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task CancelChangingScriptTabKeepsSourceAndSelectionAndBuiltinsNeverReorder()
    {
        using var environment = new UiTestEnvironment();
        var window = new EffectLibraryWindow();
        var script = new EffectScriptPreset(Guid.NewGuid(), "Example", BuiltinEffectScripts.Get("fade-in").Source);
        try
        {
            window.UpdateEffects([script], script.Id);
            window.SelectPage(EffectLibraryPage.EFFECTS);
            window.Show();
            var model = window.ViewModel.Effects;
            model.Source = "unfinished";
            model.ConfirmLeaveAsync = () => Task.FromResult(2);
            Assert.False(await model.SelectBuiltInPageAsync(true));
            Assert.Equal("unfinished", model.Source);
            Assert.False(model.IsBuiltInPage);
            Assert.Equal(script.Id, model.SelectedEffect!.Id);
            model.ConfirmLeaveAsync = () => Task.FromResult(1);
            Assert.True(await model.SelectBuiltInPageAsync(true));
            var list = UiTestActions.Find<ListBox>(window, "EffectScriptList");
            var browser = list.GetVisualAncestors().OfType<LibraryBrowser>().Single();
            Assert.All(list.Items.Cast<EffectScriptLibraryItem>(), item => Assert.True(item.IsBuiltin));
            Assert.False(browser.CanManage);
            Assert.False(browser.MoveDownCommand.CanExecute(null));
            Assert.True(model.IsReadOnly);
            Assert.False(model.DeleteCommand.CanExecute(null));
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaTheory]
    [InlineData(0, "Renamed", true)]
    [InlineData(1, "First", true)]
    [InlineData(2, "First", false)]
    public async Task ChangingRoleOrPageResolvesNameDraft(int decision, string savedName, bool leaves)
    {
        using var environment = new UiTestEnvironment();
        await using var context = new DesktopApplicationContext(new(environment.DirectoryPath));
        await context.Initialization;
        await context.VoiceLibrary.CreateRoleAsync("First", CancellationToken.None);
        await context.VoiceLibrary.CreateRoleAsync("Second", CancellationToken.None);
        var dialogs = new StartupTestDialogService { PresetChoice = decision };
        using var coordinator = new EffectLibraryWindowCoordinator(context, _ => dialogs);
        var owner = new Window();
        owner.Show();
        try
        {
            await coordinator.OpenAsync(owner, page: EffectLibraryPage.VOICES);
            var window = coordinator.Window!;
            var voices = window.ViewModel.Voices;
            voices.StartRenameCommand.Execute(null);
            voices.RoleNameDraft = "Renamed";
            var list = UiTestActions.Find<ListBox>(window, "VoiceRoles");
            list.SelectedIndex = 1;
            await voices.SelectionCompletion;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(savedName, context.EffectLibrary.Snapshot.Voices[0].Speaker.Name);
            Assert.Equal(leaves ? 1 : 0, list.SelectedIndex);
            Assert.Equal(!leaves, voices.IsRenaming);
            if (!leaves)
            {
                Assert.False(await window.ViewModel.SelectPageAsync(EffectLibraryPage.STYLES));
                Assert.Equal(EffectLibraryPage.VOICES, window.CurrentPage);
                Assert.Equal("Renamed", voices.RoleNameDraft);
                window.Close();
                await window.CloseCompletion;
                Assert.True(window.IsVisible);
            }
        }
        finally
        {
            coordinator.Dispose();
            await coordinator.DisposalCompletion;
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task MultiDragScrollsThroughVirtualizedItemsAndRejectsAnExternalChange()
    {
        using var environment = new UiTestEnvironment();
        var window = new EffectLibraryWindow { Width = 940, Height = 620 };
        var styles = Enumerable.Range(0, 100).Select(index => new SubtitleStylePreset(Guid.NewGuid(), $"Style {index}", new())).ToArray();
        var model = window.ViewModel;
        var revision = Guid.NewGuid();
        var commits = new List<IReadOnlyList<Guid>>();
        model.GetRevision = () => revision;
        model.SaveOrderAsync = (order, ids) =>
        {
            commits.Add(ids);
            return Task.CompletedTask;
        };
        try
        {
            window.UpdateStyles(styles);
            window.Show();
            model.Styles.SelectStyles(styles[1].Id, [styles[1].Id, styles[3].Id]);
            var list = UiTestActions.Find<ListBox>(window, "StyleList");
            var browser = list.GetVisualAncestors().OfType<LibraryBrowser>().Single();
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(list.GetRealizedContainers().Count() < styles.Length);
            var from = Handle(window, list, 1);
            var to = Handle(window, list, 0) - new Vector(0, 8);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            revision = Guid.NewGuid();
            window.MouseUp(to, MouseButton.Left);
            Assert.Empty(commits);

            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Assert.Equal([styles[1].Id, styles[3].Id, styles[0].Id], Assert.Single(commits).Take(3));
            Assert.Equal(2, list.Selection.Count);
            var edge = list.TranslatePoint(new Point(18, list.Bounds.Height - 1), window)!.Value;
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (scroll.Offset.Y < list.Bounds.Height && DateTime.UtcNow < deadline)
            {
                await Task.Delay(45);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            window.MouseUp(edge, MouseButton.Left);
            Assert.True(scroll.Offset.Y >= list.Bounds.Height);
            Assert.Equal(2, commits.Count);
            Assert.True(commits[1].ToList().IndexOf(styles[1].Id) > 10);

            UiTestActions.Click(window, UiTestActions.Find<Button>(browser, "ResourceActions"));
            Assert.True(list.ContextMenu!.IsOpen);
            var entries = list.ContextMenu.Items.OfType<MenuItem>().ToArray();
            Assert.Contains(entries, item => item.Command == browser.MoveUpCommand);
            Assert.Contains(entries, item => item.Command == model.Styles.DeleteCommand);
            list.ContextMenu.Close();
            list.ScrollIntoView(0);
            window.UpdateLayout();
            var other = Handle(window, list, 2) + new Vector(32, 0);
            window.MouseDown(other, MouseButton.Right);
            window.MouseUp(other, MouseButton.Right);
            Assert.True(list.ContextMenu.IsOpen);
            Assert.Same(styles[2], Assert.Single(list.Selection.SelectedItems));
            list.ContextMenu.Close();
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
        }
    }

    [AvaloniaTheory]
    [InlineData("ja-JP", 940, 620)]
    [InlineData("en-US", 1100, 760)]
    [InlineData("zh-CN", 1360, 910)]
    public async Task ResourcePanelsFollowThemeAndKeepActionsInsideViewport(string language, int width, int height)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var window = new EffectLibraryWindow { Width = width, Height = height };
        var style = new SubtitleStylePreset(Guid.NewGuid(), "Example", new());
        var effect = new EffectScriptPreset(Guid.NewGuid(), "Example", BuiltinEffectScripts.Get("fade-in").Source);
        var app = Avalonia.Application.Current!;
        try
        {
            window.UpdateStyles([style], style.Id);
            window.UpdateEffects([effect], effect.Id);
            window.Show();
            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                window.RequestedThemeVariant = variant;
                var surface = variant == ThemeVariant.Light ? "#FAF9F6" : "#101524";
                var accent = variant == ThemeVariant.Light ? "#905700" : "#A494F0";
                WorkbenchThemeColors.Apply(app, accent, InterfacePalette.Light with { Surface = surface }, InterfacePalette.Dark with { Surface = surface });
                foreach (var (page, name) in new[]
                         {
                             (EffectLibraryPage.STYLES, "StyleList"),
                             (EffectLibraryPage.EFFECTS, "EffectScriptList"),
                             (EffectLibraryPage.VOICES, "VoiceRoles"),
                             (EffectLibraryPage.EXPORT_PRESETS, "ExportPresetList")
                         })
                {
                    window.SelectPage(page);
                    var list = UiTestActions.Find<ListBox>(window, name);
                    Assert.Equal(Color.Parse(surface), Assert.IsAssignableFrom<ISolidColorBrush>(list.Background).Color);
                    var visible = new Rect(window.ClientSize).Inflate(1);
                    Assert.True(visible.Contains(new Rect(list.TranslatePoint(default, window)!.Value, list.Bounds.Size)));
                    if (list.ContainerFromIndex(0) is ListBoxItem row)
                    {
                        var presenter = row.GetVisualDescendants().OfType<ContentPresenter>().First(item => item.Name == "PART_ContentPresenter");
                        Assert.Equal(Color.Parse(accent), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
                    }
                    var navigation = UiTestActions.Find<ListBox>(window, "Navigation");
                    Assert.Equal(5, navigation.ItemCount);
                    foreach (var tab in navigation.GetRealizedContainers().OfType<ListBoxItem>())
                    {
                        var label = tab.GetVisualDescendants().OfType<TextBlock>().Single();
                        if (label.IsEffectivelyVisible)
                        {
                            var right = label.TranslatePoint(default, tab)!.Value.X + label.TextLayout.Width;
                            Assert.True(right <= tab.Bounds.Width + 1, $"{language} {label.Text} {right} > {tab.Bounds.Width}");
                        }
                        else
                        {
                            var icon = tab.GetVisualDescendants().OfType<Material.Icons.Avalonia.MaterialIcon>().Single();
                            Assert.True(icon.IsEffectivelyVisible);
                            Assert.Equal(label.Text, ToolTip.GetTip(tab));
                            Assert.InRange(Math.Abs(icon.TranslatePoint(new Point(icon.Bounds.Width / 2, 0), tab)!.Value.X - tab.Bounds.Width / 2), 0, 1);
                        }
                    }
                    foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(control =>
                                 control.IsEffectivelyVisible && control.Parent is StackPanel { Name: { } panelName } && panelName.EndsWith("Toolbar", StringComparison.Ordinal)))
                    {
                        var bounds = new Rect(button.TranslatePoint(default, window)!.Value, button.Bounds.Size);
                        Assert.True(visible.Contains(bounds), $"{language} {button.Name} {bounds}");
                    }
                }
            }
        }
        finally
        {
            window.CloseImmediately();
            await window.DisposalCompletion;
            WorkbenchThemeColors.Apply(app, WorkbenchPreferences.DEFAULT_ACCENT_COLOR, InterfacePalette.Light, InterfacePalette.Dark);
        }
    }

    private static Point Handle(Window window, ListBox list, int index)
    {
        var handle = list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<Border>().Single(child => child.Classes.Contains("drag-handle"));
        return handle.TranslatePoint(new(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
    }

    private static IEnumerable<Guid> ReadIds(EffectLibrarySnapshot snapshot, EffectLibraryPage page) => page switch
    {
        EffectLibraryPage.STYLES => snapshot.Styles.Presets.Select(value => value.Id),
        EffectLibraryPage.EFFECTS => snapshot.Effects.Presets.Select(value => value.Id),
        EffectLibraryPage.VOICES => snapshot.Voices.Select(value => value.Speaker.Id),
        EffectLibraryPage.EXPORT_PRESETS => snapshot.ExportPresets.Presets.Select(value => value.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(page))
    };
}
