using AegiNext.Application.Presets;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Keep the option to import rows with decision-making identities and real-time language tags.</summary>
public sealed class EffectLibraryImportDecisionChoice : ObservableObject
{
    private readonly bool merge;

    internal EffectLibraryImportDecisionChoice(EffectLibraryImportDecision decision, bool merge = false)
    {
        Decision = decision;
        this.merge = merge;
    }

    public EffectLibraryImportDecision Decision { get; }
    public string Text => Localization.Get("EffectLibrary." + (Decision switch
    {
        EffectLibraryImportDecision.IMPORT => merge ? "VoiceMerge" : "ImportDecision",
        EffectLibraryImportDecision.MERGE_PROFILE => "VoiceMergeProfile",
        EffectLibraryImportDecision.AS_NEW_VERSION => "VoiceNewVersion",
        EffectLibraryImportDecision.REPLACE => "ReplaceDecision",
        _ => "SkipDecision"
    }));

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Text));
    }
}
