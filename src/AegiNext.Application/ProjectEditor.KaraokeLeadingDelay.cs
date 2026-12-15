using AegiNext.Core.Timing;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>Use a reversible transaction to leave white space before the sentence, shift all the text horizontally, and keep the start and end of the subtitle intact.</summary>
    public void SetKaraokeLeadingDelay(Guid subtitleId, MediaTime delay, MediaTime animationOffset)
    {
        Apply("Edit karaoke leading delay", document => ProjectEditingOperations.SetKaraokeLeadingDelay(
            document, subtitleId, delay, animationOffset));
    }
}
