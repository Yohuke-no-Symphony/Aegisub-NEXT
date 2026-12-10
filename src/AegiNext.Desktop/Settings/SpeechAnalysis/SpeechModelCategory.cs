using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Identifies a model family and the model currently in use.</summary>
public sealed class SpeechModelCategory : ObservableObject
{
    private readonly string labelKey;

    internal SpeechModelCategory(string labelKey, MaterialIconKind icon, SpeakerModelKind? speakerKind = null)
    {
        this.labelKey = labelKey;
        Icon = icon;
        SpeakerKind = speakerKind;
    }

    public string Label => Localization.Get(labelKey);
    public MaterialIconKind Icon { get; }
    public string CurrentModelName => Installed.FirstOrDefault(item => item.IsActive)?.Name ?? Localization.Get("Settings.SpeakerModelsNone");
    internal SpeakerModelKind? SpeakerKind { get; }
    internal bool IsWhisper => SpeakerKind is null;
    internal IReadOnlyList<SpeechModelEntry> Installed { get; private set; } = [];
    internal IReadOnlyList<SpeechModelEntry> Available { get; private set; } = [];

    internal void RefreshCatalog(IReadOnlyList<SpeechModelEntry> installed, IReadOnlyList<SpeechModelEntry> available)
    {
        Installed = installed;
        Available = available;
        OnPropertyChanged(nameof(CurrentModelName));
    }

    internal void RefreshLanguage()
    {
        foreach (var item in Installed.Concat(Available))
        {
            item.RefreshLanguage();
        }
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(CurrentModelName));
    }
}
