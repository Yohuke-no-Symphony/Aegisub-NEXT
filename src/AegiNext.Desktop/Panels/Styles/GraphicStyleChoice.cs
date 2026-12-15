using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Panels.Styles;

/// <summary>Maintaining the identity of the selected options means that language updates only affect the displayed text.</summary>
internal sealed class GraphicStyleChoice(string localizationKey) : ObservableObject
{
    private string label = Localization.Get(localizationKey);

    public string Label
    {
        get => label;
        private set => SetProperty(ref label, value);
    }

    internal void RefreshLanguage() => Label = Localization.Get(localizationKey);
}
