using System.Globalization;
using AegiNext.Application.Speakers;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Settings.Speakers;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>One local version of a character's voice model.</summary>
public sealed class VoiceModelRow
{
    private const string EXTRACTOR_PREFIX = "3D-Speaker ";
    private readonly VoiceModelsViewModel owner;

    internal VoiceModelRow(VoiceModelsViewModel owner, SpeakerVoiceModel model, bool active, string fingerprint)
    {
        this.owner = owner;
        Model = model;
        IsActive = active;
        SamplesChanged = model.Metadata.LibraryFingerprint != fingerprint;
        IsCompatible = SpeakerModelCatalog.IsCompatible(model, owner.Extractor.VerifiedPackage);
        ExtractorName = SpeakerModelCatalog.Packages.FirstOrDefault(item => item.Id == model.Compatibility.ModelId)?.Name
            ?? model.Compatibility.ModelId;
    }

    internal SpeakerVoiceModel Model { get; }
    public bool IsActive { get; }
    public bool IsCompatible { get; }
    public bool SamplesChanged { get; }
    public string ExtractorName { get; }
    public string ShortExtractorName => ExtractorName.StartsWith(EXTRACTOR_PREFIX, StringComparison.Ordinal)
        ? ExtractorName[EXTRACTOR_PREFIX.Length..] : ExtractorName;
    public string Version => $"v{Model.Version}";
    public string Created => Model.CreatedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public int SampleTotal => Model.SampleCount;
    public string Score => Model.Metadata.Consistency?.ToString("F3", CultureInfo.CurrentCulture) ?? "—";
    public bool ShowBadge => !owner.Extractor.IsBusy && (IsActive || !IsCompatible);
    public bool ShowSwitch => !owner.Extractor.IsBusy && !IsCompatible && !IsActive;
    public string Badge => IsActive && !IsCompatible ? Localization.Get("EffectLibrary.VoicePaused") : Status;
    public string SampleCount => Localization.Format("EffectLibrary.VoiceSampleCount", SampleTotal);
    public string Status => Localization.Get(owner.Extractor.IsBusy
        ? "Settings.SpeakerModelsVerifying"
        : IsCompatible
            ? IsActive ? "EffectLibrary.VoiceApplied" : "EffectLibrary.VoiceInactive"
            : IsActive ? "EffectLibrary.VoiceAppliedIncompatible" : "EffectLibrary.VoiceIncompatible");
    public string ApplyLabel => Localization.Get(IsActive ? "EffectLibrary.VoiceUnapply" : "EffectLibrary.VoiceApply");
    public IReadOnlyList<VoiceModelEvidence> Evidence => owner.BuildEvidence(Model);

    public string CompactConsistency => Localization.Format("EffectLibrary.VoiceConsistency", Score);
    public string Consistency => Model.Metadata.Consistency.HasValue
        ? CompactConsistency
        : Localization.Get(Model.SampleCount == 1 ? "EffectLibrary.VoiceSingleSample" : "EffectLibrary.VoiceScoreUnavailable");

    public string Details
    {
        get
        {
            var compatibility = Model.Compatibility;
            return Localization.Format("EffectLibrary.VoiceModelDetails", Version, Created, ExtractorName,
                compatibility.ModelId, compatibility.ModelSha256, compatibility.AlgorithmVersion, compatibility.Dimension,
                SampleCount, TimelineTimeText.Format(Model.Duration), FileSizeFormatter.Format(Model.SizeBytes),
                Localization.Get(Model.IsImported ? "EffectLibrary.VoiceImported" : "EffectLibrary.VoiceLocal"),
                Consistency, Localization.Get(SamplesChanged ? "EffectLibrary.VoiceSamplesChanged" : "EffectLibrary.VoiceSamplesUnchanged"),
                compatibility.PreprocessingVersion, compatibility.NormalizationVersion, compatibility.ExtractionVersion);
        }
    }

    public IAsyncRelayCommand ManageExtractorCommand => owner.Extractor.ManageCommand;
    public IAsyncRelayCommand ApplyCommand => owner.ApplyCommand;
    public IAsyncRelayCommand ExportCommand => owner.ExportCommand;
    public IAsyncRelayCommand RemoveCommand => owner.RemoveCommand;
}
