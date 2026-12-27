using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Startup;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectCanvasSettingsUiTests
{
    [AvaloniaFact]
    public async Task GeneralPageAppliesOneCompleteCanvasDraftAndPersistsWithoutAProject()
    {
        using var environment = new UiTestEnvironment();
        var context = new DesktopApplicationContext(new(environment.DirectoryPath), new() { Language = "en-US", Volume = 0.25f });
        using var coordinator = new SettingsWindowCoordinator(context);
        var owner = new Window();
        try
        {
            await context.Initialization;
            owner.Show();
            await coordinator.OpenAsync(owner, page: SettingsPage.APPEARANCE);
            var window = Assert.IsType<SettingsWindow>(coordinator.Window);
            var spacing = UiTestActions.Find<NumericDraftInput>(window, "EffectCanvasGridSpacingInput");
            var box = Assert.Single(spacing.GetVisualDescendants().OfType<TextBox>());
            var background = UiTestActions.Find<ColorDraftInput>(window, "EffectCanvasBackgroundInput");
            var grid = UiTestActions.Find<ColorDraftInput>(window, "EffectCanvasGridColorInput");
            var toggle = UiTestActions.Find<ToggleSwitch>(window, "EffectCanvasGridSwitch");
            var model = window.ViewModel.EffectCanvas;
            Assert.Same(model.BackgroundDraft, background.Draft);
            Assert.Same(model.GridDraft, grid.Draft);
            var changes = 0;
            model.Changed += (_, _) => changes++;
            background.FindControl<TextBox>("ColorInput")!.Text = "#111122";
            grid.FindControl<TextBox>("ColorInput")!.Text = "#555566";
            toggle.IsChecked = false;
            Assert.True(box.Focus());
            box.Text = "0";
            window.SelectPage(SettingsPage.MEDIA);
            Localization.SetLanguage("zh-CN");
            window.SelectPage(SettingsPage.APPEARANCE);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.ViewModel.HasError);
            Assert.Equal("0", spacing.RawText);
            Assert.True(box.Focus());
            UiTestActions.Press(window, Key.Escape);
            Assert.Equal("24", spacing.RawText);
            Assert.False(window.ViewModel.HasError);
            Assert.Equal("#111122", model.BackgroundDraft.HexText);
            box.Text = "36";
            Assert.Equal(new EffectCanvasPreferences(), context.Preferences.EffectCanvas);
            UiTestActions.Click(window, "ApplyEffectCanvas");
            await context.Completion;
            Assert.Equal(1, changes);
            var applied = new EffectCanvasPreferences
            {
                BackgroundColor = "#111122", GridColor = "#555566", GridSpacing = 36, ShowGrid = false
            };
            Assert.Equal(applied, context.Preferences.EffectCanvas);
            Assert.Equal(applied, context.PreferencesStore.Load().EffectCanvas);
            Assert.Equal(0.25f, context.Preferences.Volume);
            UiTestActions.Click(window, "ResetEffectCanvas");
            Assert.Equal("24", spacing.RawText);
            UiTestActions.Click(window, "CancelEffectCanvas");
            Assert.Equal("36", spacing.RawText);
            Assert.Equal(1, changes);
            UiTestActions.Click(window, "ResetEffectCanvas");
            UiTestActions.Click(window, "ApplyEffectCanvas");
            await context.Completion;
            Assert.Equal(2, changes);
            Assert.Equal(new EffectCanvasPreferences(), context.PreferencesStore.Load().EffectCanvas);
        }
        finally
        {
            coordinator.Close();
            owner.Close();
            await context.DisposeAsync();
        }
    }
}
