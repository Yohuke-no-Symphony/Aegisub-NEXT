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
    public bool CanUninstall => IsInstalled && Speaker?.InApplicationDirectory != true;
    public bool CanActivate => CanUninstall && !IsActive;
    public string Size => FileSizeFormatter.Format(byteLength);
    public string Status => Localization.Get(IsInstalled && Speaker?.InApplicationDirectory == true
        ? "Settings.SpeechModelAutoLoad" : IsActive ? "Settings.SpeechModelInUse"
        : IsInstalled ? "Settings.McpSpeechInstalledTab"
        : Speaker is { CanDownload: false } ? "Settings.SpeechModelLocalOnly" : "Settings.McpSpeechAvailableTab");

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Size));
        OnPropertyChanged(nameof(Status));
    }
}
