using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Colors;

/// <summary>同一项界面颜色在浅色和深色主题中的独立输入草稿。</summary>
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
