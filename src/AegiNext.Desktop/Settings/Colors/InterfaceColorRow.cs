using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Colors;

/// <summary>The color of the same interface is independently set in both light and dark themes. Draft.</summary>
public sealed class InterfaceColorRow(string labelKey, Func<InterfacePalette, string> read) : ObservableObject
{
    public string Label => Localization.Get(labelKey);
    public ColorDraft Light { get; } = new() { IsAlphaEnabled = false };
    public ColorDraft Dark { get; } = new() { IsAlphaEnabled = false };

    internal string Read(InterfacePalette palette) => read(palette);

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Label));
        Light.RefreshLanguage();
        Dark.RefreshLanguage();
    }
}
