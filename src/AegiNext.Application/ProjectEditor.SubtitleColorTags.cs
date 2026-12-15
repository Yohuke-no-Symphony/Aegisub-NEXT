using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>You can set or clear the project color mark for the selected subtitle using a revocable transaction.</summary>
    public void SetSubtitleColorTag(IReadOnlyCollection<Guid> subtitleIds, Guid? tagId)
    {
        Apply("Set subtitle color tag", document => ProjectEditingOperations.SetSubtitleColorTag(document, subtitleIds, tagId));
    }

    /// <summary>Use a revocable transaction to import the personal tag definition and assign it to the selected subtitle. This does not synchronize with existing project definitions.</summary>
    public void ApplySubtitleColorTag(IReadOnlyCollection<Guid> subtitleIds, SubtitleColorTag template)
    {
        Apply("Set subtitle color tag", document => ProjectEditingOperations.ApplySubtitleColorTag(document, subtitleIds, template));
    }
}
