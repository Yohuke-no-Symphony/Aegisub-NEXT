using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Panels.Timeline;

internal sealed class SpeakerRosterChoice(Guid id, string name, bool selected) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public bool Selected
    {
        get => selected;
        set => SetProperty(ref selected, value);
    }
}
