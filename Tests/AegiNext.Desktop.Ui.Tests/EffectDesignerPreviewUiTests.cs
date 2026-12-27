using AegiNext.Core.Effects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Rendering;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerPreviewUiTests
{
    [AvaloniaFact]
    public async Task SwitchingSourcesAndChangingTheSelectionNeverTouchesTheProjectOrPlayback()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        var first = context.Session.Editor.AddSubtitle(new(2), new(5), "First");
        var second = context.Session.Editor.AddSubtitle(new(6), new(8), "Second");
        context.Session.SelectCue(first);
        var original = context.Session.Editor.Snapshot;
        var playback = context.Controller.Snapshot.Position;
        using var preview = new EffectDesignerPreview();
        preview.Initialize(context.Session, context.Session.ApplicationContext);
        preview.UpdateSource(BuiltinEffectScripts.Get("fade-in").Source);
        var window = new Window { Width = 330, Height = 360, Content = preview };
        try
        {
            window.Show();
            await PresentAsync(preview);
            Assert.Null(preview.Snapshot.Request!.Input.ProjectTarget);
            UiTestActions.Click(window, "DesignerPreviewPlay");
            Assert.False(preview.Snapshot.IsPlaying);
            var mode = UiTestActions.Find<ComboBox>(window, "DesignerPreviewMode");
            mode.SelectedIndex = 1;
            await PresentAsync(preview);
            var input = preview.Snapshot.Request!.Input;
            var target = Assert.IsType<EffectDesignerPreviewTarget>(input.ProjectTarget);
            Assert.Same(original, target.Document);
            Assert.Equal(new MediaTime(2), target.Origin);
            Assert.Equal(new MediaTime(3), input.Options.Duration);
            Assert.Equal(context.Session.SelectedLayer!.Id, Assert.Single(target.LayerIds));
            var slider = UiTestActions.Find<Slider>(window, "DesignerPreviewPosition");
            slider.Value = 1;
            await PresentAsync(preview);
            Assert.Equal(new MediaTime(1), preview.Snapshot.Position);
            context.Session.SelectCue(second);
            await PresentAsync(preview);
            var secondTarget = preview.Snapshot.Request!.Input.ProjectTarget!;
            Assert.Equal(new MediaTime(6), secondTarget.Origin);
            Assert.Equal(new MediaTime(2), preview.Snapshot.Request.Input.Options.Duration);
            Assert.NotEqual(target.LayerIds[0], secondTarget.LayerIds[0]);
            Assert.Same(original, context.Session.Editor.Snapshot);
            Assert.Equal(playback, context.Controller.Snapshot.Position);

            mode.SelectedIndex = 0;
            await PresentAsync(preview);
            Assert.Null(preview.Snapshot.Request!.Input.ProjectTarget);
            Assert.Same(original, context.Session.Editor.Snapshot);
            Assert.Equal(playback, context.Controller.Snapshot.Position);
        }
        finally
        {
            window.Close();
            preview.Dispose();
            await preview.DisposalCompletion;
        }
    }

    [AvaloniaFact]
    public async Task MissingSelectionClearsOldFrameAndNeverFallsBackToTheSample()
    {
        await using var context = new MainWindowTestContext();
        using var preview = new EffectDesignerPreview();
        preview.Initialize(context.Session, context.Session.ApplicationContext);
        preview.UpdateSource(BuiltinEffectScripts.Get("fade-in").Source);
        var window = new Window { Width = 330, Height = 360, Content = preview };
        try
        {
            window.Show();
            await PresentAsync(preview);
            UiTestActions.Find<ComboBox>(window, "DesignerPreviewMode").SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(preview.Snapshot.Request);
            Assert.Null(UiTestActions.Find<VideoFramePresenter>(window, "DesignerPreviewFrame").Source);
            var error = UiTestActions.Find<TextBlock>(window, "DesignerPreviewError");
            Assert.True(error.IsVisible);
            Assert.Equal(Localization.Get("EffectDesigner.PreviewNoSelection"), error.Text);
            preview.UpdateSource(BuiltinEffectScripts.Get("letter-bounce").Source);
            UiTestActions.Find<ComboBox>(window, "DesignerPreviewMode").SelectedIndex = 0;
            await PresentAsync(preview);
            Assert.False(error.IsVisible);
            Assert.Empty(context.Session.Editor.Snapshot.Layers);
            Assert.False(context.Session.Editor.CanUndo);
        }
        finally
        {
            window.Close();
            preview.Dispose();
            await preview.DisposalCompletion;
        }
    }

    [AvaloniaFact]
    public async Task ComparisonViewsKeepTheSameNormalizedPositionWithoutStartingTheirOwnClock()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        using var left = new EffectDesignerPreview();
        using var right = new EffectDesignerPreview();
        var window = new Window
        {
            Width = 330, Height = 380,
            Content = new StackPanel { Children = { left, right } }
        };
        try
        {
            foreach (var view in new[] { left, right })
            {
                view.UseComparisonMode();
                view.Initialize(null, application);
                view.SeekFraction(0.25);
            }
            left.UpdateSource(BuiltinEffectScripts.Get("fade-in").Source);
            right.UpdateSource(BuiltinEffectScripts.Get("letter-bounce").Source);
            window.Show();
            foreach (var view in new[] { left, right })
            {
                await PresentAsync(view);
                Assert.False(view.Snapshot.IsPlaying);
                Assert.Equal(new MediaTime(1, 2), view.Snapshot.Position);
                Assert.False(view.FindControl<Slider>("DesignerPreviewPosition")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<TextBox>("DesignerPreviewText")!.IsEffectivelyVisible);
                view.SeekFraction(0.75);
            }
            right.UpdateSource(BuiltinEffectScripts.Get("fade-in").Source);
            await PresentAsync(right);
            await PresentAsync(left);
            Assert.Equal(new MediaTime(3, 2), left.Snapshot.Position);
            Assert.Equal(left.Snapshot.Position, right.Snapshot.Position);
            left.SeekFraction(1);
            Assert.Equal(new MediaTime(47, 24), left.Snapshot.Position);
            right.UpdateSource("invalid");
            Assert.NotNull(Assert.IsType<EffectDesignerPreviewViewModel>(right.DataContext).Error);
            Assert.Null(right.Snapshot.Request);
        }
        finally
        {
            window.Close();
            left.Dispose();
            right.Dispose();
            await Task.WhenAll(left.DisposalCompletion, right.DisposalCompletion);
        }
    }

    private static async Task PresentAsync(EffectDesignerPreview preview)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        Task completion;
        do
        {
            preview.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            completion = preview.Completion;
            await completion.WaitAsync(timeout.Token);
            Dispatcher.UIThread.RunJobs();
        }
        while (completion != preview.Completion);
        Assert.Null(preview.Snapshot.Error);
        var model = Assert.IsType<EffectDesignerPreviewViewModel>(preview.DataContext);
        Assert.True(Assert.Single(preview.GetVisualDescendants().OfType<VideoFramePresenter>()).Source is not null,
            $"Mode={model.Mode}, PreviewError={model.Error}, Busy={preview.Snapshot.IsBusy}, Generation={preview.Snapshot.Generation}, Request={preview.Snapshot.Request?.Revision}");
    }
}
