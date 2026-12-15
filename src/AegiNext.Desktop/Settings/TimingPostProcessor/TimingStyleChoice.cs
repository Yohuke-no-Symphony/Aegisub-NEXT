using CommunityToolkit.Mvvm.ComponentModel;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Settings.TimingPostProcessor;

/// <summary>In the global style library, styles that can be associated with processing parameters are listed. It is recommended to keep using these styles for stable purposes.</summary>
public sealed class TimingStyleChoice(Guid id, string name, TimingPostProcessorOptions? options,
    bool isSelected = false) : ObservableObject
{
    private bool selected = isSelected;

    public string Name { get; } = name;
    public Guid Id { get; } = id;
    public TimingPostProcessorOptions? Options { get; } = options;
    public bool IsAssociated => Options is not null;

    public bool IsSelected
    {
        get => selected;
        set => SetProperty(ref selected, value);
    }
}
