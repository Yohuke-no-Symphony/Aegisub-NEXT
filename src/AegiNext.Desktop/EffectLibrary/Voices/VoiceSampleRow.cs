using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>Presentation of one stored recording and its original source, independent of the source media.</summary>
public sealed class VoiceSampleRow : ObservableObject
{
    private readonly VoiceLibraryViewModel library;
    private double? progress;

    internal VoiceSampleRow(SpeakerVoiceClip clip, VoiceLibraryViewModel library)
    {
        Clip = clip;
        this.library = library;
        if (clip.Origin is { Start: { } start, End: { } end })
        {
            var from = TimelineTimeText.Format(start);
            var to = TimelineTimeText.Format(end);
            TimeRange = to.StartsWith("00:", StringComparison.Ordinal)
                ? $"{from[3..]} – {to[3..]}"
                : $"{from} – {to}";
        }
    }

    internal SpeakerVoiceClip Clip { get; }
    private string? TimeRange { get; }
    public string SourceName => Clip.Origin?.FileName ?? Localization.Get("EffectLibrary.VoiceUnknownSource");
    public string SourceDetails => Clip.Origin?.Kind switch
    {
        SpeakerVoiceOriginKind.FILE => Localization.Get("EffectLibrary.VoiceSourceFile"),
        SpeakerVoiceOriginKind.RANGE => Localization.Format("EffectLibrary.VoiceSourceRange", TimeRange!),
        SpeakerVoiceOriginKind.UTTERANCE => Localization.Format("EffectLibrary.VoiceSourceUtterance", TimeRange!),
        _ => string.Empty
    };
    public bool HasSourceDetails => !string.IsNullOrEmpty(SourceDetails);
    public string WaveColor => library.SelectedColor;
    public string CompactSource => TimeRange ?? SourceDetails;
    public string AddedAt => Clip.AddedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Duration => Localization.Format("EffectLibrary.VoiceSampleDuration",
        (double)Clip.Duration.Numerator / Clip.Duration.Denominator);
    public string AuditionLabel => Localization.Get(IsPlaying ? "EffectLibrary.VoiceStopAudition" : "EffectLibrary.VoiceAudition");
    public IAsyncRelayCommand AuditionCommand => library.AuditionCommand;
    public IAsyncRelayCommand ExportCommand => library.ExportSampleCommand;
    public IAsyncRelayCommand RemoveCommand => library.RemoveSampleCommand;
    public Task<ImmutableArray<float>> Waveform => library.GetWaveformAsync(Clip);
    public double? Progress => progress;
    public bool IsPlaying => progress.HasValue;

    internal void SetProgress(double? value)
    {
        var wasPlaying = IsPlaying;
        if (SetProperty(ref progress, value, nameof(Progress)) && wasPlaying != IsPlaying)
        {
            OnPropertyChanged(nameof(IsPlaying));
            OnPropertyChanged(nameof(AuditionLabel));
        }
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(SourceName));
        OnPropertyChanged(nameof(SourceDetails));
        OnPropertyChanged(nameof(CompactSource));
        OnPropertyChanged(nameof(AddedAt));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(AuditionLabel));
    }
}
