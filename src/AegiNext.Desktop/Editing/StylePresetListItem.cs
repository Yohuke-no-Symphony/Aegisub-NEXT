using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Editing;

internal sealed record StylePresetListItem(Guid Id, string Name, SubtitleStyle? Style = null)
{
    public override string ToString()
    {
        return Name;
    }
}
