using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public sealed partial class ProjectEditor
{
    /// <summary>It uses a one-time revocable transaction to merge electoral districts, thereby creating a visual overlay.</summary>
    public void ApplySubtitleKaraokeStyleRange(Guid subtitleId, int utf16Start, int utf16Length,
        KaraokeVisualStyleEdit edit)
    {
        ApplySubtitleKaraokeStyleRange(subtitleId, utf16Start, utf16Length, KaraokeVisualState.ACTIVE, edit);
    }

    /// <summary>It uses a visual overlay to combine the specified state of electoral areas in a single, reversible transaction.</summary>
    public void ApplySubtitleKaraokeStyleRange(Guid subtitleId, int utf16Start, int utf16Length,
        KaraokeVisualState state, KaraokeVisualStyleEdit edit)
    {
        Apply("Apply karaoke character style", document => ProjectEditingOperations.ApplySubtitleKaraokeStyleRange(
            document, subtitleId, utf16Start, utf16Length, state, edit));
    }

    /// <summary>Use a one-time revocable transaction to clear the activation of the selected zone.</summary>
    public void ClearSubtitleKaraokeStyleRange(Guid subtitleId, int utf16Start, int utf16Length)
    {
        ClearSubtitleKaraokeStyleRange(subtitleId, utf16Start, utf16Length, KaraokeVisualState.ACTIVE);
    }

    /// <summary>Use a one-time reversible transaction to remove the visual indication of the selected state.</summary>
    public void ClearSubtitleKaraokeStyleRange(Guid subtitleId, int utf16Start, int utf16Length, KaraokeVisualState state)
    {
        Apply("Clear karaoke character style", document => ProjectEditingOperations.ClearSubtitleKaraokeStyleRange(
            document, subtitleId, utf16Start, utf16Length, state));
    }
}
