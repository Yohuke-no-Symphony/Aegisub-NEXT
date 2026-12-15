using AegiNext.SubtitleFormats;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Commit advanced ASS-edited text, masks, and animations in a single undoable transaction.</summary>
    public void ApplyAssTextEdit(Guid subtitleId, AssTextEditResult edited)
    {
        Apply("Edit ASS subtitle", document => ProjectEditingOperations.ApplyAssTextEdit(document, subtitleId, edited));
    }
}
