using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Media.Analysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class SettingsPaletteUiTests
{
    [AvaloniaTheory]
    [InlineData(WorkbenchTheme.DARK, "#232A36", "#283546")]
    [InlineData(WorkbenchTheme.LIGHT, "#F2F5F9", "#E5EFEA")]
    public async Task SectionColorCoversHeaderAndContentAndPersistsForOnlyTheEditedTheme(
        WorkbenchTheme theme, string initial, string custom)
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        var original = context.Session.Preferences with { Theme = theme };
        context.Session.UpdatePreferences(original);
        var document = context.Session.DocumentSnapshot;
        var section = new PropertySection { Header = "Typography", Content = new Border { Height = 48 }, IsExpanded = true };
        var host = new Window
        {
            Width = 280, Height = 140, Content = new StackPanel { Children = { section } },
            RequestedThemeVariant = context.Window.ActualThemeVariant
        };
        try
        {
            host.Show();
            context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
            var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
            settings.SelectPage(SettingsPage.COLORS);
            var rows = UiTestActions.Find<ItemsControl>(settings, "InterfaceColorRows");
            var row = Assert.Single(rows.GetVisualDescendants().OfType<PropertyRowControl>(),
                item => Equals(item.Header, Localization.Get("Settings.Interface.SectionBackground")));
            var picker = Assert.IsType<ColorDraftInput>(row.Content);
            Assert.Equal(initial, picker.Draft!.HexText);
            var header = UiTestActions.Find<ToggleButton>(section, "PART_HeaderSite");
            AssertSectionColor(initial);
            Type(settings, picker.FindControl<TextBox>("ColorInput")!, custom);
            UiTestActions.Press(settings, Key.Enter);
            AssertSectionColor(custom);
            section.IsExpanded = false;
            AssertSectionColor(custom);
            Assert.Equal(header.Bounds.Height, section.Bounds.Height);
            await context.Session.ApplicationContext.Completion;
            var saved = context.Session.PreferencesStore.Load();
            Assert.Equal(original.LightPalette.Surface, saved.LightPalette.Surface);
            Assert.Equal(original.DarkPalette.Surface, saved.DarkPalette.Surface);
            Assert.Equal(theme == WorkbenchTheme.LIGHT ? custom : "#F2F5F9", saved.LightPalette.SectionBackground);
            Assert.Equal(theme == WorkbenchTheme.DARK ? custom : "#232A36", saved.DarkPalette.SectionBackground);
            await RespondToResetAsync(settings, theme == WorkbenchTheme.LIGHT ? "Settings.Light" : "Settings.Dark",
                dialog => UiTestActions.Click(dialog, "MessageBoxOkButton"));
            Assert.False(section.IsExpanded);
            AssertSectionColor(initial);
            Assert.Same(document, context.Session.DocumentSnapshot);

            void AssertSectionColor(string hex)
            {
                host.UpdateLayout();
                using var pixels = RenderPixels(section);
                var expected = SKColor.Parse(hex);
                var x = pixels.Width - 16;
                Assert.Equal(expected, pixels.GetPixel(x, (int)header.Bounds.Height / 2));
                if (section.IsExpanded)
                {
                    Assert.Equal(expected, pixels.GetPixel(x, (int)header.Bounds.Height + 4));
                    Assert.Equal(expected, pixels.GetPixel(x, pixels.Height - 20));
                }
            }
        }
        finally
        {
            host.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(WorkbenchTheme.SYSTEM, "ja-JP")]
    [InlineData(WorkbenchTheme.LIGHT, "en-US")]
    [InlineData(WorkbenchTheme.DARK, "zh-CN")]
    public void ColorTabsStartOnTheActualThemeAndSwitchDraftsWithoutChangingAppearance(WorkbenchTheme theme, string language)
    {
        using var environment = new UiTestEnvironment();
        Localization.SetLanguage(language);
        var preferences = new WorkbenchPreferences { Theme = theme };
        var window = new SettingsWindow(preferences);
        try
        {
            window.Width = window.MinWidth;
            window.Show();
            window.SelectPage(SettingsPage.COLORS);
            var actual = window.ActualThemeVariant;
            var light = UiTestActions.Find<SegmentedRadioButton>(window, "LightColorsTab");
            var dark = UiTestActions.Find<SegmentedRadioButton>(window, "DarkColorsTab");
            var reset = UiTestActions.Find<Button>(window, "ResetColorsButton");
            Assert.Equal(actual == ThemeVariant.Light, light.IsChecked);
            Assert.Equal(actual == ThemeVariant.Dark, dark.IsChecked);
            Assert.Equal(Localization.Get("Settings.Light"), light.Content);
            Assert.Equal(Localization.Get("Settings.Dark"), dark.Content);
            foreach (var tab in new[] { light, dark })
            {
                var position = tab.TranslatePoint(default, reset)!.Value;
                Assert.True(position.X + tab.Bounds.Width < 0);
                Assert.Equal(0, position.Y, 1);
                Assert.Equal(reset.Bounds.Height, tab.Bounds.Height);
            }

            var changes = new List<SettingsColorsChangedEventArgs>();
            window.ColorsChanged += (_, change) => changes.Add(change);
            var low = UiTestActions.Find<ColorDraftInput>(window, "AudioLowPicker");
            var preview = UiTestActions.Find<AudioGraphPreviewControl>(window, "AudioPalettePreview");
            var start = UiTestActions.Find<ColorDraftInput>(window, "TimelineStartLinePicker");
            UiTestActions.Click(window, dark);
            Assert.Equal("#121C16", low.Draft!.HexText);
            Assert.Equal("#75D4A4FF", start.Draft!.HexText);
            Type(window, low.FindControl<TextBox>("ColorInput")!, "#bad");
            UiTestActions.Press(window, Key.Enter);
            UiTestActions.Click(window, light);
            Assert.True(light.IsChecked);
            Assert.False(dark.IsChecked);
            Assert.Equal("#F2F5F8", low.Draft!.HexText);
            Assert.Equal(low.Draft.HexText, preview.Palette.Low);
            Assert.Equal("#168653FF", start.Draft!.HexText);
            Assert.False(low.Draft.HasError);
            window.UpdatePreferences(preferences);
            window.RefreshLanguage();
            Assert.True(light.IsChecked);
            UiTestActions.Click(window, dark);
            Assert.True(low.Draft!.HasError);
            Assert.Equal("#bad", low.Draft.HexText);
            Assert.Equal(actual, window.ActualThemeVariant);
            Assert.Empty(changes);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task RestoreDefaultColorsDiscardsInvalidDraftsAndPersistsOnlyColors()
    {
        await using var context = new MainWindowTestContext();
        var original = context.Session.Preferences with
        {
            AccentColor = "#B54880", AudioGraph = AudioGraphPalettes.Get(2), Theme = WorkbenchTheme.DARK,
            Language = "en-US", Volume = 0.4f, WindowMenuOnMac = true
        };
        context.Session.UpdatePreferences(original);
        var document = context.Session.DocumentSnapshot;
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        var accent = UiTestActions.Find<ColorDraftInput>(settings, "AccentPicker");
        var high = UiTestActions.Find<ColorDraftInput>(settings, "AudioHighPicker");
        Type(settings, accent.FindControl<TextBox>("ColorInput")!, "#bad");
        UiTestActions.Press(settings, Key.Enter);
        Type(settings, high.FindControl<TextBox>("ColorInput")!, "#wrong");
        UiTestActions.Press(settings, Key.Enter);
        Assert.True(accent.Draft!.HasError);
        Assert.True(high.Draft!.HasError);
        var changes = new List<SettingsColorsChangedEventArgs>();
        settings.ColorsChanged += (_, value) => changes.Add(value);
        await RespondToResetAsync(settings, "Settings.Dark", dialog =>
        {
            Assert.Empty(changes);
            UiTestActions.Click(dialog, "MessageBoxCancelButton");
        });
        Assert.Equal(original, context.Session.Preferences);
        Assert.Equal("#bad", accent.Draft.HexText);
        Assert.Equal("#wrong", high.Draft.HexText);
        Assert.Empty(changes);

        await RespondToResetAsync(settings, "Settings.Dark", dialog => UiTestActions.Click(dialog, "MessageBoxOkButton"));
        var defaults = new WorkbenchPreferences();
        var expected = original with { AccentColor = defaults.AccentColor, AudioGraph = defaults.AudioGraph };
        Assert.Equal(expected, context.Session.Preferences);
        Assert.Single(changes);
        Assert.False(accent.Draft.HasError);
        Assert.False(high.Draft.HasError);
        Assert.False(accent.Draft.IsDirty);
        Assert.False(high.Draft.IsDirty);
        Assert.Equal(0, UiTestActions.Find<ComboBox>(settings, "AudioPaletteCombo").SelectedIndex);
        Assert.Same(document, context.Session.DocumentSnapshot);
        await context.Session.ApplicationContext.Completion;
        var store = context.Session.PreferencesStore;
        var workspace = await DesktopGlobalWorkspaceState.Open(store.DirectoryPath).ReadAsync();
        Assert.NotNull(workspace?.Preferences);
        Assert.Equal(expected, workspace.Preferences.Apply(store.Load()));
        Assert.Null(store.LoadError);

        settings.Close();
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        Assert.Equal(defaults.AccentColor, settings.ViewModel.Colors.AccentColor);
        Assert.Equal(defaults.AudioGraph, settings.ViewModel.Colors.AudioGraph);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualPaletteKeyboardSelectionReturnsDirectlyToClassicAcrossRefreshAndReopen(bool light)
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        var original = context.Session.Preferences with { Theme = light ? WorkbenchTheme.LIGHT : WorkbenchTheme.DARK };
        context.Session.UpdatePreferences(original);
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        var combo = UiTestActions.Find<ComboBox>(settings, "AudioPaletteCombo");
        foreach (var index in new[] { 1, 0, 2, 0, 3, 0, 1, 2, 3, 0 })
        {
            SelectPalette(settings, combo, index);
            Assert.Equal(index, combo.SelectedIndex);
            var expected = AudioGraphPalettes.Get(index, light);
            Assert.Equal(light ? original with { LightAudioGraph = expected } : original with { AudioGraph = expected },
                context.Session.Preferences);
            settings.RefreshLanguage();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(index, combo.SelectedIndex);
            Assert.Equal(index, settings.ViewModel.Colors.SchemeIndex);
        }

        SelectPalette(settings, combo, 2);
        settings.Close();
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        combo = UiTestActions.Find<ComboBox>(settings, "AudioPaletteCombo");
        Assert.Equal(2, combo.SelectedIndex);
        SelectPalette(settings, combo, 0);
        Assert.Equal(original, context.Session.Preferences);
    }

    [AvaloniaFact]
    public async Task ActualColorsPageAppliesAndPersistsWithoutEditingTheProjectOrDiscardingInvalidColor()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        context.Session.UpdatePreferences(context.Session.Preferences with { Theme = WorkbenchTheme.DARK });
        var document = context.Session.DocumentSnapshot;
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        var high = UiTestActions.Find<ColorDraftInput>(settings, "AudioHighPicker");
        var input = high.FindControl<TextBox>("ColorInput")!;
        Type(settings, input, "#bad");
        UiTestActions.Press(settings, Key.Enter);
        Assert.True(high.Draft!.HasError);
        Assert.True(context.Session.Preferences.AudioGraph.UseClassicSpectrum);
        settings.SelectPage(SettingsPage.APPEARANCE);
        UiTestActions.Find<ComboBox>(settings, "ThemeCombo").SelectedIndex = 1;
        settings.SelectPage(SettingsPage.COLORS);
        Assert.Equal("#132F59", input.Text);
        Assert.False(high.Draft!.HasError);
        UiTestActions.Click(settings, "DarkColorsTab");
        Assert.Equal("#bad", input.Text);
        Assert.True(high.Draft.HasError);
        settings.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Assert.True(input.Focus());
        UiTestActions.Press(settings, Key.Escape);
        Assert.False(high.Draft.HasError);
        UiTestActions.Find<ComboBox>(settings, "AudioPaletteCombo").SelectedIndex = 1;
        Assert.Equal(AudioGraphPalettes.Get(1), context.Session.Preferences.AudioGraph);
        Assert.Equal(context.Session.Preferences.AudioGraph, UiTestActions.Find<AudioGraphPreviewControl>(settings, "AudioPalettePreview").Palette);
        Type(settings, input, "#F0A020");
        UiTestActions.Press(settings, Key.Enter);
        Assert.Equal("#F0A020", context.Session.Preferences.AudioGraph.High);
        Assert.Equal(AudioGraphPalettes.CUSTOM_INDEX, settings.ViewModel.Colors.SchemeIndex);
        Assert.False(high.Draft.IsDirty);
        Assert.Same(document, context.Session.DocumentSnapshot);
        await context.Session.ApplicationContext.Completion;
        var saved = context.Session.PreferencesStore.Load();
        Assert.Equal(context.Session.Preferences.AudioGraph, saved.AudioGraph);
        Assert.Equal(context.Session.Preferences.LightAudioGraph, saved.LightAudioGraph);

        Capture(settings, "settings-colors.png");
        settings.Close();
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        Assert.True(settings.ViewModel.EditingLightColors);
        UiTestActions.Click(settings, "DarkColorsTab");
        Assert.Equal("#F0A020", UiTestActions.Find<ColorDraftInput>(settings, "AudioHighPicker").Draft!.HexText);
        Assert.Equal(AudioGraphPalettes.CUSTOM_INDEX, UiTestActions.Find<ComboBox>(settings, "AudioPaletteCombo").SelectedIndex);
        Assert.Same(document, context.Session.DocumentSnapshot);
    }

    [AvaloniaFact]
    public async Task EditingAndResettingTheOtherSchemePreservesTheCurrentThemeAndItsColors()
    {
        await using var context = new MainWindowTestContext();
        await context.Session.ApplicationContext.Initialization;
        var original = context.Session.Preferences with
        {
            Theme = WorkbenchTheme.DARK,
            AccentColor = "#98B7FE",
            DarkPalette = InterfacePalette.Dark with { Background = "#282828" },
            AudioGraph = AudioGraphPalettes.Get(2),
            TimelineClips = new() { AdaptToTheme = false, SelectedClip = "#AABBCC55" },
            TimelineGrid = new() { TrackSeparator = "#AABBCC33" }
        };
        context.Session.UpdatePreferences(original);
        var document = context.Session.DocumentSnapshot;
        var folders = UiTestActions.Find<TreeView>(context.Window, "FolderTree");
        Assert.True(folders.TryFindResource("TreeViewItemBackgroundSelected", out var darkSelection));
        Assert.Equal(Color.Parse(original.AccentColor), Assert.IsAssignableFrom<ISolidColorBrush>(darkSelection).Color);
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        settings.SelectPage(SettingsPage.COLORS);
        var changes = new List<SettingsColorsChangedEventArgs>();
        settings.ColorsChanged += (_, change) => changes.Add(change);
        UiTestActions.Click(settings, "LightColorsTab");
        var combo = UiTestActions.Find<ComboBox>(settings, "AudioPaletteCombo");
        Assert.Equal(0, combo.SelectedIndex);
        var rows = UiTestActions.Find<ItemsControl>(settings, "InterfaceColorRows");
        var interfaceInputs = rows.GetVisualDescendants().OfType<ColorDraftInput>().ToArray();
        Assert.Equal(9, interfaceInputs.Length);
        Commit(interfaceInputs[0], "#FAFAEB");
        Commit(UiTestActions.Find<ColorDraftInput>(settings, "AccentPicker"), "#207A51");
        SelectPalette(settings, combo, 1);
        Commit(UiTestActions.Find<ColorDraftInput>(settings, "TimelineSelectedClipPicker"), "#BBAAFF80");
        Commit(UiTestActions.Find<ColorDraftInput>(settings, "TimelineTrackSeparatorPicker"), "#99886655");
        var expected = original with
        {
            LightAccentColor = "#207A51",
            LightPalette = InterfacePalette.Light with { Background = "#FAFAEB" },
            LightAudioGraph = AudioGraphPalettes.Get(1, isLight: true),
            LightTimelineClips = original.LightTimelineClips with { AdaptToTheme = false, SelectedClip = "#BBAAFF80" },
            LightTimelineGrid = original.LightTimelineGrid with { TrackSeparator = "#99886655" }
        };
        Assert.Equal(expected, context.Session.Preferences);
        Assert.Equal(ThemeVariant.Dark, settings.ActualThemeVariant);
        var selectedTab = UiTestActions.Find<SegmentedRadioButton>(settings, "LightColorsTab");
        Assert.Equal(Color.Parse(original.AccentColor), Assert.IsAssignableFrom<ISolidColorBrush>(selectedTab.Foreground).Color);
        Assert.Equal(Color.Parse(original.DarkPalette.Background), Assert.IsAssignableFrom<ISolidColorBrush>(settings.Background).Color);
        UiTestActions.Click(settings, "DarkColorsTab");
        Assert.Equal(2, combo.SelectedIndex);
        UiTestActions.Click(settings, "LightColorsTab");
        Assert.Equal(1, combo.SelectedIndex);
        Assert.Equal(5, changes.Count);
        await RespondToResetAsync(settings, "Settings.Light", dialog => dialog.Close());
        Assert.Equal(expected, context.Session.Preferences);
        Assert.Equal(5, changes.Count);
        context.Session.UpdatePreferences(expected with { Theme = WorkbenchTheme.LIGHT });
        Assert.True(folders.TryFindResource("TreeViewItemBackgroundSelected", out var lightSelection));
        Assert.Equal(Color.Parse(expected.LightAccentColor), Assert.IsAssignableFrom<ISolidColorBrush>(lightSelection).Color);
        Assert.Equal(Color.Parse(expected.LightAccentColor), Assert.IsAssignableFrom<ISolidColorBrush>(selectedTab.Foreground).Color);
        Assert.Equal(Color.Parse(expected.LightPalette.Background), Assert.IsAssignableFrom<ISolidColorBrush>(settings.Background).Color);
        await RespondToResetAsync(settings, "Settings.Light", dialog => UiTestActions.Click(dialog, "MessageBoxOkButton"));
        Assert.Equal(original with { Theme = WorkbenchTheme.LIGHT }, context.Session.Preferences);
        Assert.Equal(6, changes.Count);
        Assert.All(changes, change => Assert.True(change.IsLight));
        Assert.Same(document, context.Session.DocumentSnapshot);

        void Commit(ColorDraftInput picker, string text)
        {
            Type(settings, picker.FindControl<TextBox>("ColorInput")!, text);
            UiTestActions.Press(settings, Key.Enter);
        }
    }

    [AvaloniaFact]
    public void SpectrumPixelsRecolorTheExistingAnalysisAndKeepViewport()
    {
        using var environment = new UiTestEnvironment();
        using var timeline = new SubtitleTimelineControl();
        var window = new Window { Width = 520, Height = 220, Content = timeline, RequestedThemeVariant = ThemeVariant.Dark };
        try
        {
            window.Show();
            window.UpdateLayout();
            timeline.SetDocument(new ProjectDocument(), null, null);
            timeline.SetSpectrogram(new SpectrogramData(2, 1, new MediaTime(10), [0, 255], [0, 0, 0, 0]));
            timeline.PixelsPerSecond = (timeline.Bounds.Width - timeline.HeaderWidth) / 10;
            var viewport = timeline.Viewport;
            var original = Pixel(timeline);
            timeline.SetAudioGraphPalette(AudioGraphPalettes.Get(1));
            Assert.Equal(new SKColor(217, 247, 255), Pixel(timeline));
            Assert.NotEqual(original, Pixel(timeline));
            Assert.Equal(viewport, timeline.Viewport);
            timeline.SetAudioGraphPalette(AudioGraphPalettes.Get(1), new() { UseClassicSpectrum = false, High = "#336699" });
            Assert.Equal(new SKColor(217, 247, 255), Pixel(timeline));
            window.RequestedThemeVariant = ThemeVariant.Light;
            Assert.Equal(new SKColor(51, 102, 153), Pixel(timeline));
            window.RequestedThemeVariant = ThemeVariant.Dark;
            Assert.Equal(new SKColor(217, 247, 255), Pixel(timeline));
            Assert.Equal(viewport, timeline.Viewport);
            timeline.SetAudioGraphPalette(new());
            Assert.Equal(original, Pixel(timeline));
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task RespondToResetAsync(SettingsWindow settings, string themeKey, Action<CommonMessageBox> respond)
    {
        UiTestActions.Click(settings, "ResetColorsButton");
        var reset = settings.ViewModel.Colors.ResetColorsCommand.ExecutionTask!;
        var dialog = await UiTestActions.WaitForMessageBoxAsync(settings, reset);
        try
        {
            Assert.True(UiTestActions.Find<Button>(dialog, "MessageBoxCancelButton").IsFocused);
            Assert.Equal(Localization.Get("Settings.ResetColors"), dialog.Title);
            Assert.Contains(Localization.Get(themeKey), UiTestActions.Find<SelectableTextBlock>(dialog, "MessageBoxMessage").Text);
            Assert.Equal(Localization.Get("Settings.Reset"), UiTestActions.Find<Button>(dialog, "MessageBoxOkButton").Content);
            respond(dialog);
            await reset.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally
        {
            dialog.CloseIfOpen();
        }
    }

    private static SKColor Pixel(SubtitleTimelineControl timeline)
    {
        using var pixels = RenderPixels(timeline);
        var x = (int)(timeline.HeaderWidth + (timeline.Bounds.Width - timeline.HeaderWidth) * 0.75);
        var y = (int)(timeline.RulerHeight + (timeline.Bounds.Height - timeline.RulerHeight) * 0.75);
        return pixels.GetPixel(x, y);
    }

    private static SKBitmap RenderPixels(Control control)
    {
        using var target = new RenderTargetBitmap(new((int)control.Bounds.Width, (int)control.Bounds.Height), new(96, 96));
        target.Render(control);
        using var stream = new MemoryStream();
        target.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    private static void Type(Window window, TextBox input, string text)
    {
        input.BringIntoView();
        window.UpdateLayout();
        Assert.True(input.Focus());
        input.SelectAll();
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void SelectPalette(Window window, ComboBox combo, int index)
    {
        combo.BringIntoView();
        window.UpdateLayout();
        Assert.True(combo.Focus());
        for (var item = combo.SelectedIndex; item > 0; item--)
        {
            UiTestActions.Press(window, Key.Up);
        }
        for (var item = 0; item < index; item++)
        {
            UiTestActions.Press(window, Key.Down);
        }
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Capture(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("AEGINEXT_UI_CAPTURE_DIRECTORY");
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name), PngBitmapEncoderOptions.Default);
    }
}
