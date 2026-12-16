using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Colors;

/// <summary>A localized interface color and its draft for one theme.</summary>
public sealed class InterfaceColorRow(string labelKey, Func<InterfacePalette, string> read) : ObservableObject
{
    public string Label => Localization.Get(labelKey);
    public ColorDraft Draft { get; } = new() { IsAlphaEnabled = false };

    internal string Read(InterfacePalette palette) => read(palette);

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Label));
        Draft.RefreshLanguage();
    }
}
