using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Koumori;

/// <summary>The model's stable identity and the language in which it is displayed.</summary>
public sealed class KoumoriModelSourceChoice(KoumoriModelSource source) : ObservableObject
{
    private string label = string.Empty;

    public KoumoriModelSource Source { get; } = source;
    public string Label => label;

    internal void UpdateLabel(string value)
    {
        SetProperty(ref label, value, nameof(Label));
    }
}
