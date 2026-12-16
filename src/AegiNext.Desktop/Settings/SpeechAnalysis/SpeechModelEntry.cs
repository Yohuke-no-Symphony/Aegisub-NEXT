using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>A model catalog row with its installed and active state.</summary>
public sealed class SpeechModelEntry : ObservableObject
{
    private readonly long byteLength;

    internal SpeechModelEntry(McpSpeechModel model, bool installed, bool active = false)
    {
        Whisper = model;
        Id = model.Id;
        Name = model.DisplayName;
        byteLength = model.ByteLength;
        IsInstalled = installed;
        IsActive = active;
    }

    internal SpeechModelEntry(SpeakerModelPackage model, bool installed, bool active = false)
    {
        Speaker = model;
        Id = model.Id;
        Name = model.Name;
        byteLength = model.ByteLength;
        IsInstalled = installed;
        IsActive = active;
    }

    internal McpSpeechModel? Whisper { get; }
    internal SpeakerModelPackage? Speaker { get; }
    internal string Id { get; }
    public string Name { get; }
    public bool IsInstalled { get; }
    public bool IsActive { get; }
    public bool CanActivate => IsInstalled && !IsActive;
    public string Size => FileSizeFormatter.Format(byteLength);
    public string Status => Localization.Get(IsActive ? "Settings.SpeechModelInUse"
        : IsInstalled ? "Settings.McpSpeechInstalledTab" : "Settings.McpSpeechAvailableTab");

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Size));
        OnPropertyChanged(nameof(Status));
    }
}
