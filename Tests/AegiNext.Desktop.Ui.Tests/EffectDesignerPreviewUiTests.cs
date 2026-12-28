using AegiNext.Core.Effects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.EffectDesigner;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Styling;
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
    public async Task ParameterReferencesFollowValidPreviewEditsAndSourceChangesOnly()
    {
        await using var context = new MainWindowTestContext();
        var original = context.Session.Editor.Snapshot;
        using var preview = new EffectDesignerPreview();
        preview.Initialize(context.Session, context.Session.ApplicationContext);
        var inputs = preview.Inputs;
        var changes = new List<EffectScriptParameterValue?>();
        inputs.ParameterValuesChanged += () => changes.Add(inputs.ParameterValues?.GetValueOrDefault("scale"));
        var source = BuiltinEffectScripts.Get("pop-out").Source;
        preview.UpdateSource(source);
        var scale = Assert.Single(inputs.Parameters!.Rows, row => row.Name == "scale");
        var initial = scale.Definition.DefaultValue;
        Assert.Equal(initial, Assert.Single(changes));

        var window = new Window { Width = 330, Height = 360, Content = preview };
        try
        {
            window.Show();
            preview.SeekFraction(0.5);
            await PresentAsync(preview);
            Assert.Single(changes);

            var half = scale.Choices.Single(choice => choice.Label == "Half");
            scale.Choose(half);
            Assert.Equal(half.Value, changes[^1]);
            Assert.Equal(half.Value, preview.Snapshot.Request!.Input.Parameters["scale"]);
            preview.UpdateSource(source + "\n");
            Assert.Equal(3, changes.Count);
            Assert.Equal(half.Value, changes[^1]);
            scale.Restore();
            Assert.Equal(3, changes.Count);

            var current = Assert.Single(inputs.Parameters!.Rows, row => row.Name == "scale");
            current.X.RawText = "-";
            Assert.Null(inputs.ParameterValues);
            Assert.Null(changes[^1]);
            Assert.Null(preview.Snapshot.Request);
            current.Restore();
            Assert.Equal(initial, changes[^1]);
            Assert.Equal(initial, preview.Snapshot.Request!.Input.Parameters["scale"]);
            preview.ClearSource();
            Assert.Null(inputs.ParameterValues);
            Assert.Null(changes[^1]);
            Assert.Same(original, context.Session.Editor.Snapshot);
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

    [AvaloniaTheory]
    [InlineData("zh-CN", 320, 1.0, false)]
    [InlineData("en-US", 352, 1.5, true)]
    [InlineData("ja-JP", 450, 2.0, false)]
    [InlineData("ja-JP", 320, 2.0, true)]
    public async Task CompactPreviewRetainsItsViewportAndOptionsAcrossPanelSizes(string language, double width,
        double scaling, bool dark)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var application = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await application.Initialization;
        Localization.SetLanguage(language);
        using var preview = new EffectDesignerPreview
        {
            Width = width, Height = 330, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        preview.Initialize(null, application);
        var source = BuiltinEffectScripts.Get("letter-bounce").Source;
        preview.UpdateSource(source);
        preview.SeekFraction(0.5);
        var window = new Window
        {
            Content = preview, Width = 820, Height = 520,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            window.SetRenderScaling(scaling);
            await PresentAsync(preview);
            var viewport = preview.FindControl<Border>("DesignerPreviewViewport")!;
            var viewportHeight = viewport.Bounds.Height;
            Assert.True(viewportHeight >= 140);
            var progress = preview.FindControl<Slider>("DesignerPreviewPosition")!;
            Assert.True(progress.Bounds.Width >= 60);
            foreach (var name in new[] { "DesignerPreviewMode", "DesignerPreviewOptions", "DesignerPreviewKaraoke",
                         "DesignerPreviewPlay", "DesignerPreviewLoop", "DesignerPreviewPosition", "DesignerPreviewTime",
                         "DesignerPreviewText", "DesignerPreviewDuration" })
            {
                var control = preview.FindControl<Control>(name)!;
                var topLeft = control.TranslatePoint(default, preview)!.Value;
                var bounds = new Rect(topLeft, control.Bounds.Size);
                Assert.True(control.IsEffectivelyVisible && bounds.Width > 0 && bounds.Height > 0 &&
                    new Rect(preview.Bounds.Size).Contains(bounds), $"{name} is clipped at {language} {width}: {bounds}");
            }
            var options = preview.FindControl<Button>("DesignerPreviewOptions")!;
            UiTestActions.Click(window, options);
            var flyout = Assert.IsType<Flyout>(options.Flyout);
            Assert.True(flyout.IsOpen);
            var panel = Assert.IsType<StackPanel>(flyout.Content);
            var drafts = Assert.Single(panel.GetVisualDescendants().OfType<EffectScriptParameterEditor>());
            Assert.NotEmpty(drafts.Drafts!.Rows);
            Assert.Equal(viewportHeight, viewport.Bounds.Height);
            flyout.Hide();
            preview.Height = 430;
            window.UpdateLayout();
            Assert.True(viewport.Bounds.Height > viewportHeight);
            preview.ClearSource();
            Assert.Null(preview.Snapshot.Request);
            Assert.Null(preview.FindControl<VideoFramePresenter>("DesignerPreviewFrame")!.Source);
            Assert.Null(Assert.IsType<EffectDesignerPreviewViewModel>(preview.DataContext).Parameters);
            preview.UpdateSource(source);
            await PresentAsync(preview);
            Assert.Equal(MediaTime.Zero, preview.Snapshot.Position);
        }
        finally
        {
            window.Close();
            preview.Dispose();
            await preview.DisposalCompletion;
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
