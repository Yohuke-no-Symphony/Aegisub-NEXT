using AegiNext.Application.Speakers;
using AegiNext.Core.Timing;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using Avalonia.Headless.XUnit;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectLibraryExportSampleUiTests
{
    [AvaloniaFact]
    public void SameNameSamplesKeepTheirTimeRangesAndOrdinalsAcrossLanguageChanges()
    {
        using var environment = new UiTestEnvironment();
        var range = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.RANGE, "episode.mp4",
            new MediaTime(83456, 1000), new MediaTime(87456, 1000));
        var crossingHour = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.UTTERANCE, "episode.mp4",
            new MediaTime(3598), new MediaTime(3602));
        var file = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.FILE, "episode.mp4");
        SpeakerVoiceOrigin?[] origins = [range, file, crossingHour, file, crossingHour, null, null];
        var audio = new float[SpeakerWaveFile.SAMPLE_RATE * 4];
        var clips = new List<SpeakerVoiceClip>();
        for (var index = 0; index < origins.Length; index++)
        {
            var path = Path.Combine(environment.DirectoryPath, $"clip-{index}.wav");
            audio[index] = 0.5f;
            SpeakerWaveFile.Write(path, audio);
            audio[index] = 0;
            clips.Add(new([.. File.ReadAllBytes(path)], DateTimeOffset.UnixEpoch.AddSeconds(index), origins[index]));
        }

        var voice = new SpeakerVoiceProfile(SpeakerVoiceLibraryService.CreateRole("Alpha"), [.. clips]);
        var samples = new EffectLibraryExportNode(voice).Leaves.ToArray();
        Assert.Equal(clips, samples.Select(node => node.Clip!));
        foreach (var language in new[] { "zh-CN", "ja-JP", "en-US" })
        {
            Localization.SetLanguage(language);
            var duration = Localization.Format("EffectLibrary.VoiceSampleDuration", 4d);
            Assert.All(samples.Take(5), node => Assert.Equal("episode.mp4", node.Name));
            Assert.Equal($"01:23.456 – 01:27.456 · {duration}", samples[0].Details);
            Assert.Equal($"#1 · {duration}", samples[1].Details);
            Assert.Equal($"#1 · 00:59:58.000 – 01:00:02.000 · {duration}", samples[2].Details);
            Assert.Equal($"#2 · {duration}", samples[3].Details);
            Assert.Equal($"#2 · 00:59:58.000 – 01:00:02.000 · {duration}", samples[4].Details);
            Assert.All(samples.Skip(5), node => Assert.Equal(Localization.Get("EffectLibrary.VoiceUnknownSource"), node.Name));
            Assert.Equal($"#1 · {duration}", samples[5].Details);
            Assert.Equal($"#2 · {duration}", samples[6].Details);
        }
    }
}
