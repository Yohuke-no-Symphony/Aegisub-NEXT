using AegiNext.Desktop.Updates;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.Updates;

/// <summary>Maintain the stable identity of the update channel, as well as its current display name in the target language.</summary>
public sealed class UpdateChannelChoice(UpdateChannel channel) : ObservableObject
{
    private string label = string.Empty;

    public UpdateChannel Channel { get; } = channel;
    public string Label => label;

    internal void UpdateLabel(string value)
    {
        SetProperty(ref label, value, nameof(Label));
    }
}
