using AegiNext.Desktop.EffectLibrary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Panels.Styles;
using AegiNext.Desktop.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class StylesPanelLayoutUiTests
{
    [AvaloniaTheory]
    [InlineData(320, true)]
    [InlineData(480, false)]
    public async Task PresetCardsRenderAndSupportKeyboardAndPointerSelectionBeforeApplying(double width, bool dark)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await context.Session.Styles.Completion;
        for (var index = 0; index < 12; index++)
        {
            await context.Session.Styles.UpsertAsync(new(Guid.NewGuid(), $"Preset {index:00}", new()
            {
                FontSize = 52 + index,
                Fill = new(0.4 + index * 0.05, 0.1, 0.2)
            }));
        }
        var cueId = context.Session.Editor.AddSubtitle(new(0), new(4), "Subtitle preview fixture");
        context.Session.SelectCue(cueId);
        var model = context.ViewModel.Styles.Subtitle;
        model.SelectedPreset = model.Presets[0];
        var view = new StylesPanelView(context.ViewModel.Styles, context.Session);
        var window = new Window
        {
            Width = width, Height = 720, Content = view, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            var picker = UiTestActions.Find<SubtitleStylePresetPicker>(view, "SubtitleStylePresetCombo");
            var selectorPoint = AssertPointerHits(window, picker);
            var original = context.Session.DocumentSnapshot;
            window.MouseDown(selectorPoint, MouseButton.Left);
            window.MouseUp(selectorPoint, MouseButton.Left);
            Flush(window);

            Assert.True(picker.IsDropDownOpen);
            var first = Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(0));
            var second = Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(1));
            var nextRow = Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(3));
            var popupRoot = TopLevel.GetTopLevel(first)!;
            popupRoot.UpdateLayout();
            var grid = Assert.IsType<SubtitleStylePresetGrid>(picker.ItemsPanelRoot);
            var scroller = grid.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.InRange(grid.Bounds.Width, 200, window.ClientSize.Width);
            Assert.Equal(first.Bounds.Top, second.Bounds.Top);
            Assert.True(second.Bounds.Left > first.Bounds.Right);
            Assert.True(nextRow.Bounds.Top > second.Bounds.Bottom);
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
            var surface = scroller.GetVisualAncestors().OfType<Border>().Single(border => border.Name == "PopupBorder");
            Assert.Equal(new CornerRadius(10), surface.CornerRadius);
            Assert.Equal(new Thickness(7), first.Padding);
            Assert.True(first.IsSelected);
            Assert.Contains(second.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "sans-serif · 53");

            var preview = Assert.Single(second.GetVisualDescendants().OfType<VideoFramePresenter>());
            var timeout = Stopwatch.StartNew();
            while (preview.Source is null && timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(15, TestContext.Current.CancellationToken);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(HasColoredGlyphs(Assert.IsType<WriteableBitmap>(preview.Source)));

            Assert.True(first.IsFocused);
            popupRoot.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.None, null);
            popupRoot.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.True(second.IsFocused);
            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
            popupRoot.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
            Assert.True(nextRow.IsFocused);
            popupRoot.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            popupRoot.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
            Flush(window);
            Assert.False(picker.IsDropDownOpen);
            Assert.Null(preview.Source);
            Assert.Same(model.Presets[0], model.SelectedPreset);

            window.MouseDown(selectorPoint, MouseButton.Left);
            window.MouseUp(selectorPoint, MouseButton.Left);
            Flush(window);
            second = Assert.IsType<ComboBoxItem>(picker.ContainerFromIndex(1));
            popupRoot = TopLevel.GetTopLevel(second)!;
            popupRoot.UpdateLayout();
            var cardBounds = BoundsIn(second, popupRoot);
            popupRoot.MouseDown(cardBounds.Center, MouseButton.Left);
            popupRoot.MouseUp(cardBounds.Center, MouseButton.Left);
            Flush(window);
            Assert.False(picker.IsDropDownOpen);
            var selected = Assert.IsType<StylePresetListItem>(model.SelectedPreset);
            Assert.Same(model.Presets[1], selected);
            Assert.Same(original, context.Session.DocumentSnapshot);

            var apply = UiTestActions.Find<Button>(view, "ApplyStyleButton");
            UiTestActions.Click(window, apply);
            await Assert.IsAssignableFrom<IAsyncRelayCommand>(apply.Command).ExecutionTask!;
            Assert.Equal(selected.Style!.Fill, context.Session.DocumentSnapshot.Subtitles.Single(cue => cue.Id == cueId).Style.Fill);
        }
        finally
        {
            window.Close();
            view.Dispose();
        }
    }

    private static bool HasColoredGlyphs(WriteableBitmap bitmap)
    {
        using var pixels = bitmap.Lock();
        var buffer = new byte[pixels.RowBytes * bitmap.PixelSize.Height];
        Marshal.Copy(pixels.Address, buffer, 0, buffer.Length);
        for (var row = 0; row < bitmap.PixelSize.Height; row++)
        {
            for (var column = 0; column < bitmap.PixelSize.Width; column++)
            {
                var offset = row * pixels.RowBytes + column * 4;
                if (buffer[offset + 2] > 120 && buffer[offset + 2] > buffer[offset + 1] + 30)
                {
                    return true;
                }
            }
        }
        return false;
    }

    [AvaloniaTheory]
    [InlineData(320, "en-US", false)]
    [InlineData(320, "en-US", true)]
    [InlineData(320, "zh-CN", false)]
    [InlineData(320, "zh-CN", true)]
    [InlineData(480, "en-US", false)]
    [InlineData(480, "en-US", true)]
    [InlineData(480, "zh-CN", false)]
    [InlineData(480, "zh-CN", true)]
    public async Task PresetActionsShareOneVisibleRowAndFontButtonReservesSquareHitArea(double width,
        string language, bool dark)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await context.Session.Styles.Completion;
        var preset = new SubtitleStylePreset(Guid.NewGuid(),
            "A very long subtitle style preset name 中文 123 that must leave both actions visible", new());
        await context.Session.Styles.UpsertAsync(preset);
        var cueId = context.Session.Editor.AddSubtitle(new(0), new(4), "Font dropdown fixture");
        context.Session.SelectCue(cueId);
        context.Session.UpdatePreferences(context.Session.Preferences with { Language = language });
        var view = new StylesPanelView(context.ViewModel.Styles, context.Session);
        var window = new Window
        {
            Width = width, Height = 900, Content = view,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        window.Classes.Add("business-surface");
        try
        {
            window.Show();
            Flush(window);
            var row = UiTestActions.Find<Grid>(view, "StylePresetActions");
            var selector = UiTestActions.Find<ComboBox>(view, "SubtitleStylePresetCombo");
            selector.SelectedItem = context.ViewModel.Styles.Subtitle.Presets.Single(value => value.Id == preset.Id);
            Flush(window);
            var apply = UiTestActions.Find<Button>(view, "ApplyStyleButton");
            var manage = UiTestActions.Find<Button>(view, "ManageStylesButton");
            var selectorBounds = BoundsIn(selector, row);
            var applyBounds = BoundsIn(apply, row);
            var manageBounds = BoundsIn(manage, row);
            Assert.InRange(row.Bounds.Width, 64, width);
            Assert.True(selectorBounds.Width >= 64, $"Preset selector must remain usable at {width} DIP: {selectorBounds}.");
            Assert.InRange(Math.Abs(selectorBounds.Center.Y - applyBounds.Center.Y), 0, 1);
            Assert.InRange(Math.Abs(selectorBounds.Center.Y - manageBounds.Center.Y), 0, 1);
            Assert.True(selectorBounds.Right <= applyBounds.Left);
            Assert.True(applyBounds.Right <= manageBounds.Left);
            Assert.InRange(manageBounds.Right, row.Bounds.Width - 1, row.Bounds.Width + 1);
            Assert.True(apply.IsEffectivelyEnabled);
            Assert.True(manage.IsEffectivelyEnabled);
            AssertButtonLabelFits(apply, "ApplyStyle");
            AssertButtonLabelFits(manage, "ManageStyles");
            AssertPointerHits(window, selector);
            AssertPointerHits(window, apply);
            AssertPointerHits(window, manage);

            var picker = UiTestActions.Find<FontFamilyPicker>(view, "FontCombo");
            AssertSquareFontButton(window, picker);
            var original = context.Session.DocumentSnapshot;
            AssertFontClickOpensWithoutCommitting(window, picker);
            Assert.Same(original, context.Session.DocumentSnapshot);
        }
        finally
        {
            window.Close();
            view.Dispose();
        }
    }

    [AvaloniaTheory]
    [InlineData("en-US", false)]
    [InlineData("en-US", true)]
    [InlineData("zh-CN", false)]
    [InlineData("zh-CN", true)]
    public void SettingsFontButtonKeepsSquareGeometryAndSearchDraft(string language, bool dark)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var window = new EffectLibraryWindow(new() { Language = language })
        {
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            var preset = new SubtitleStylePreset(Guid.NewGuid(), "Font fixture", new() { FontFamily = "sans-serif" });
            window.UpdateStyles([preset]);
            window.SelectPage(EffectLibraryPage.STYLES);
            var picker = UiTestActions.Find<FontFamilyPicker>(window, "FontInput");
            AssertSquareFontButton(window, picker);
            var original = window.ViewModel.Styles.Draft!.Style;
            AssertFontClickOpensWithoutCommitting(window, picker);
            Assert.Equal(original, window.ViewModel.Styles.Draft.Style);
        }
        finally
        {
            window.Close();
        }
    }

    private static void AssertButtonLabelFits(Button button, string key)
    {
        var content = Assert.IsType<StackPanel>(Assert.IsType<AegiNext.Desktop.Controls.Common.IconText>(button.Content).Content);
        var label = Assert.Single(content.Children.OfType<TextBlock>());
        Assert.Equal(Localization.Get("Workbench." + key), label.Text);
        Assert.True(content.DesiredSize.Width + button.Padding.Left + button.Padding.Right <= button.Bounds.Width + 1,
            $"The {key} label and icon must fit inside the action button: content {content.DesiredSize}, button {button.Bounds}.");
    }

    private static void AssertSquareFontButton(Window window, FontFamilyPicker picker)
    {
        picker.BringIntoView();
        Flush(window);
        var toggle = Assert.IsType<Button>(picker.InnerRightContent);
        var input = Assert.Single(picker.GetVisualDescendants().OfType<TextBox>());
        Assert.True(picker.TryFindResource("WorkbenchControlHeight", out var resource));
        var expectedSize = Assert.IsType<double>(resource);
        Assert.InRange(Math.Abs(toggle.Bounds.Width - expectedSize), 0, 1);
        Assert.InRange(Math.Abs(toggle.Bounds.Height - expectedSize), 0, 1);
        Assert.InRange(Math.Abs(toggle.Bounds.Width - toggle.Bounds.Height), 0, 0.5);
        var bounds = BoundsIn(toggle, input);
        Assert.InRange(input.Bounds.Width - bounds.Right, 0, input.BorderThickness.Right + 1);
        Assert.InRange(Math.Abs(bounds.Center.Y - input.Bounds.Height / 2), 0, 1);
        var icon = Assert.IsType<MaterialIcon>(toggle.Content);
        Assert.Equal(MaterialIconKind.ChevronDown, icon.Kind);
        var iconBounds = BoundsIn(icon, toggle);
        Assert.InRange(Math.Abs(iconBounds.Center.X - toggle.Bounds.Width / 2), 0, 1);
        Assert.InRange(Math.Abs(iconBounds.Center.Y - toggle.Bounds.Height / 2), 0, 1);
        AssertPointerHits(window, toggle);
    }

    private static void AssertFontClickOpensWithoutCommitting(Window window, FontFamilyPicker picker)
    {
        var input = Assert.Single(picker.GetVisualDescendants().OfType<TextBox>());
        var family = picker.Text;
        var commits = new List<string>();
        picker.FamilyCommitted += (_, value) => commits.Add(value.FamilyName);
        Assert.True(input.Focus());
        input.SelectAll();
        window.KeyTextInput("Unmatched font search draft");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Unmatched font search draft", picker.Text);
        picker.IsDropDownOpen = false;
        var toggle = Assert.IsType<Button>(picker.InnerRightContent);
        var point = AssertPointerHits(window, toggle);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.True(picker.IsDropDownOpen);
        Assert.True(input.IsFocused);
        Assert.Equal("Unmatched font search draft", picker.Text);
        Assert.True(picker.ItemFilter!(picker.Text, "A different font family"));
        Assert.Empty(commits);
        UiTestActions.Press(window, Key.Escape);
        Assert.False(picker.IsDropDownOpen);
        Assert.Equal(family, picker.Text);
        Assert.Empty(commits);
    }

    private static Point AssertPointerHits(Window window, Control control)
    {
        Flush(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var point = control.TranslatePoint(new(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(point);
        var hit = Assert.IsAssignableFrom<Visual>(window.InputHitTest(point.Value));
        Assert.True(ReferenceEquals(hit, control) || hit.GetVisualAncestors().Contains(control),
            $"The center of {control.Name} must be inside its visible hit area.");
        return point.Value;
    }

    private static Rect BoundsIn(Visual control, Visual relativeTo)
    {
        var origin = control.TranslatePoint(default, relativeTo);
        Assert.NotNull(origin);
        return new(origin.Value, control.Bounds.Size);
    }

    private static void Flush(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
