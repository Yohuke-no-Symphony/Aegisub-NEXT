using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>The state of the timeline view saved along with the project does not participate in the undo history of subtitle or effect content.</summary>
public sealed record TimelineViewState
{
    private const int MAXIMUM_VIEW_IDENTITIES = 100000;

    /// <summary>Independently displayed effect blocks; by default, all are collapsed. Targets that do not exist currently can be retained.</summary>
    public ImmutableArray<TimelineEffectClipId> ExpandedAnimationClips { get; init; } = [];
    /// <summary>Used only to read the folded status of attribute rows in old projects.</summary>
    public ImmutableArray<TimelineAnimationRowId> CollapsedAnimationRows { get; init; } = [];
    /// <summary>The subtitle track, scene layer, and group identities are folded together; identities that do not exist yet can be retained.</summary>
    public ImmutableArray<Guid> CollapsedTrackIds { get; init; } = [];

    /// <summary>Verify the identity of views and the budget of collections; entities or attributes that do not exist yet can be retained.</summary>
    public void Validate()
    {
        if (ExpandedAnimationClips.IsDefault || ExpandedAnimationClips.Length > MAXIMUM_VIEW_IDENTITIES)
        {
            throw new InvalidDataException("The timeline expanded effect-block collection is invalid or too large.");
        }

        var effectIdentities = new HashSet<TimelineEffectClipId>();
        foreach (var clip in ExpandedAnimationClips)
        {
            if (clip is null || clip.LayerId == Guid.Empty || clip.InstanceId == Guid.Empty || !effectIdentities.Add(clip))
            {
                throw new InvalidDataException("A timeline expanded effect-block identity is invalid or duplicated.");
            }

            SubtitleAnimationTargetValidation.ValidateIdentity(clip.Target);
        }

        if (CollapsedTrackIds.IsDefault || CollapsedTrackIds.Length > MAXIMUM_VIEW_IDENTITIES)
        {
            throw new InvalidDataException("The timeline fully collapsed track collection is invalid or too large.");
        }

        var trackIdentities = new HashSet<Guid>();
        foreach (var id in CollapsedTrackIds)
        {
            if (id == Guid.Empty || !trackIdentities.Add(id))
            {
                throw new InvalidDataException("A timeline fully collapsed track identity is invalid or duplicated.");
            }
        }

        if (CollapsedAnimationRows.IsDefault || CollapsedAnimationRows.Length > MAXIMUM_VIEW_IDENTITIES)
        {
            throw new InvalidDataException("The timeline collapsed row collection is invalid or too large.");
        }

        var identities = new HashSet<TimelineAnimationRowId>();
        foreach (var row in CollapsedAnimationRows)
        {
            if (row is null || row.OwnerId == Guid.Empty || !Enum.IsDefined(row.Scope) ||
                !AnimationPropertyMetadata.CurrentProperties.Contains(row.Property) &&
                    row.Property is not (AnimationProperty.ROTATION or AnimationProperty.ROTATION_X or AnimationProperty.ROTATION_Y) ||
                !identities.Add(row) ||
                row.TextRangeId == Guid.Empty || !Enum.IsDefined(row.State) ||
                row.TextRangeId.HasValue && !AnimationPropertyMetadata.IsTextRangeProperty(row.Property) ||
                row.State != SubtitleAnimationState.NORMAL && !AnimationPropertyMetadata.IsSubtitleVisualProperty(row.Property))
            {
                throw new InvalidDataException("A timeline collapsed row identity is invalid or duplicated.");
            }
        }
    }
}
