using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.EffectLibrary.Voices;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class VoiceTrainingLayoutUiTests
{
    [AvaloniaTheory]
    [InlineData("zh-CN")]
    [InlineData("ja-JP")]
    [InlineData("en-US")]
    public void UnknownSourceUsesOneCenteredLineAndFooterKeepsSummaryAlongsideActions(string language)
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        Localization.SetLanguage(language);
        var library = CreateLibrary(environment.DirectoryPath);
        var model = library.Models.Training;
        var window = new VoiceTrainingWindow(model)
        {
            RequestedThemeVariant = language == "zh-CN" ? ThemeVariant.Dark : ThemeVariant.Light
        };
        try
        {
            window.Show();
            var row = UiTestActions.Find<Border>(window, "VoiceTrainingRow");
            var source = UiTestActions.Find<TextBlock>(row, "VoiceTrainingSource");
            var details = UiTestActions.Find<TextBlock>(row, "VoiceTrainingSourceDetails");
            var duration = UiTestActions.Find<TextBlock>(row, "VoiceTrainingDuration");
            var play = UiTestActions.Find<Button>(row, "VoiceTrainingAudition");
            Assert.Equal(Localization.Get("EffectLibrary.VoiceUnknownSource"), source.Text);
            Assert.False(details.IsEffectivelyVisible);
            Assert.InRange(row.Bounds.Height, 46d, 54d);
            AssertAligned(row, source, UiTestActions.Find<Control>(row, "NormalRectangle"));
            AssertAligned(row, source, duration);
            AssertAligned(row, source, play);
            var withOrigin = Assert.Single(window.GetVisualDescendants().OfType<Border>(),
                element => element.Name == "VoiceTrainingRow" && element.DataContext is VoiceTrainingSample { Sample.HasSourceDetails: true });
            Assert.True(UiTestActions.Find<TextBlock>(withOrigin, "VoiceTrainingSourceDetails").IsEffectivelyVisible);
            var indicator = UiTestActions.Find<Control>(withOrigin, "NormalRectangle");
            AssertAligned(withOrigin, indicator, UiTestActions.Find<TextBlock>(withOrigin, "VoiceTrainingDuration"));
            AssertAligned(withOrigin, indicator, UiTestActions.Find<Button>(withOrigin, "VoiceTrainingAudition"));
            Assert.False(UiTestActions.Find<TextBlock>(window, "VoiceTrainingStage").IsEffectivelyVisible);
            var summary = UiTestActions.Find<TextBlock>(window, "VoiceTrainingSummary");
            var close = UiTestActions.Find<Button>(window, "VoiceCloseTraining");
            var start = UiTestActions.Find<Button>(window, "VoiceStartTraining");
            Assert.Contains(Localization.Format("EffectLibrary.VoiceSampleDuration", 8d), summary.Text);
            AssertAligned(window, summary, start);
            AssertAligned(window, close, start);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(summary.TranslatePoint(new Point(summary.Bounds.Width, 0), window)!.Value.X <=
                close.TranslatePoint(default, window)!.Value.X);
            Assert.True(start.TranslatePoint(new Point(start.Bounds.Width, start.Bounds.Height), window)!.Value.Y <= window.Bounds.Height);
            UiTestActions.Click(window, "VoiceSelectNone");
            Assert.Contains(Localization.Format("EffectLibrary.VoiceSampleDuration", 0d), summary.Text);
            Assert.False(start.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SampleWaveformsUseCharacterColorAndGiveTheDurationColumnBackToNarrowRows()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        var library = CreateLibrary(environment.DirectoryPath);
        var window = new Window { Width = 780, Height = 350, Content = new VoiceSamplesView { DataContext = library } };
        try
        {
            window.Show();
            await Task.WhenAll(library.Samples.Select(item => item.Waveform)).WaitAsync(TestContext.Current.CancellationToken);
            var wave = UiTestActions.Find<WaveformPreview>(window, "VoiceWaveform");
            var duration = UiTestActions.Find<TextBlock>(window, "VoiceSampleDuration");
            var play = UiTestActions.Find<Button>(window, "VoicePlaySample");
            var more = UiTestActions.Find<Button>(window, "VoiceSampleActions");
            Assert.Equal(Color.Parse(library.SelectedColor), Assert.IsAssignableFrom<ISolidColorBrush>(wave.WaveBrush).Color);
            AssertAligned(window, play, duration);
            AssertAligned(window, play, more);
            Assert.True(wave.TranslatePoint(new Point(wave.Bounds.Width, 0), window)!.Value.X <
                duration.TranslatePoint(default, window)!.Value.X);
            window.Width = 485;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(wave.Bounds.Width > 350);
            Assert.True(wave.TranslatePoint(default, window)!.Value.Y >=
                duration.TranslatePoint(new Point(0, duration.Bounds.Height), window)!.Value.Y);
            AssertAligned(window, play, more);
        }
        finally
        {
            window.Close();
        }
    }

    private static VoiceLibraryViewModel CreateLibrary(string directory)
    {
        var speaker = new ProjectSpeaker { Name = "Character", Color = "#537BAC" };
        var library = new VoiceLibraryViewModel();
        var audio = new float[SpeakerWaveFile.SAMPLE_RATE * 4];
        var clips = new List<SpeakerVoiceClip>();
        for (var index = 0; index < 2; index++)
        {
            audio[16] = (index + 1) * 0.25f;
            var path = Path.Combine(directory, $"recording-{index}.wav");
            SpeakerWaveFile.Write(path, audio);
            var origin = index == 0 ? null : new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.FILE, Path.GetFileName(path));
            clips.Add(new([.. File.ReadAllBytes(path)], DateTimeOffset.UtcNow.AddSeconds(index), origin));
        }
        library.UpdateSnapshot([new(speaker, [.. clips])]);
        return library;
    }

    private static void AssertAligned(Control host, Control first, Control second)
    {
        var firstCenter = first.TranslatePoint(new Point(0, first.Bounds.Height / 2), host)!.Value.Y;
        var secondCenter = second.TranslatePoint(new Point(0, second.Bounds.Height / 2), host)!.Value.Y;
        Assert.InRange(Math.Abs(firstCenter - secondCenter), 0d, 2d);
    }
}
