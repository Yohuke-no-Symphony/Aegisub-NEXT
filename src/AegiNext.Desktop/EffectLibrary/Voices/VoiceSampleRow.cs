using System.Globalization;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Display a voice sample for testing. There is no need to expose the recording file path to the view.</summary>
public sealed class VoiceSampleRow : ObservableObject
{
    private bool isPlaying;

    internal VoiceSampleRow(SpeakerVoiceClip clip) => Clip = clip;

    internal SpeakerVoiceClip Clip { get; }
    public string AddedAt => Clip.AddedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Duration => Localization.Format("EffectLibrary.VoiceSampleDuration",
        (double)Clip.Duration.Numerator / Clip.Duration.Denominator);
    public string AuditionLabel => Localization.Get(IsPlaying ? "EffectLibrary.VoiceStopAudition" : "EffectLibrary.VoiceAudition");
    public bool IsPlaying => isPlaying;

    internal void SetPlaying(bool value)
    {
        if (SetProperty(ref isPlaying, value, nameof(IsPlaying)))
        {
            OnPropertyChanged(nameof(AuditionLabel));
        }
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(AddedAt));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(AuditionLabel));
    }
}
