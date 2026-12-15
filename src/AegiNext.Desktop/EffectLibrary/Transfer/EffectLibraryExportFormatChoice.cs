using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Keep the sharing options for identity and real-time language tags.</summary>
public sealed class EffectLibraryExportFormatChoice : ObservableObject
{
    internal EffectLibraryExportFormatChoice(EffectLibraryExportFormat format)
    {
        Format = format;
    }

    public EffectLibraryExportFormat Format { get; }
    public string Text => Localization.Get("EffectLibrary." + (Format switch
    {
        EffectLibraryExportFormat.INDEPENDENT => "ExportIndependent",
        EffectLibraryExportFormat.PACKAGE => "ExportPackage",
        _ => "ExportSource"
    }));

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Text));
    }
}
