using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Editing;

internal sealed record LayerPositionPresetEdit(ScenePoint Anchor, bool SetPivot, bool ResetOffset) : LayerPositionDraftEdit
{
    internal override void ApplyTo(LayerPositionDraft target)
    {
        if (!target.SelectPreset(Anchor, SetPivot, ResetOffset))
        {
            throw new InvalidDataException("The position preset cannot be applied to the target draft.");
        }
    }
}
