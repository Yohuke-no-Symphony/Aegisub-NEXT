using System.Globalization;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>A validation vector, its recording identity and similarity to the other selected samples.</summary>
public sealed record VoiceModelEvidence(int Position, string Sha256, double? Score, VoiceSampleRow? Recording)
{
    public string Index => $"#{Position}";
    public string ShortHash => Sha256[..12];
    public string Source => Recording?.SourceName ?? Localization.Get("EffectLibrary.VoiceNoRecording");
    public string SourceDetails => Recording?.SourceDetails ?? string.Empty;
    public string ScoreText => Score?.ToString("F3", CultureInfo.CurrentCulture)
        ?? Localization.Get("EffectLibrary.VoiceScoreUnavailable");
}
