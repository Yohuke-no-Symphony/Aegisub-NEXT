using System.Text.Json.Serialization;

namespace AegiNext.Core.Projects;

/// <summary>The stable identity of the attributes in the row; the attributes of a single track are shared based on visual status, while the text-related attributes are uniquely identified by the project and are independent of visual status.</summary>
public sealed record TimelineAnimationRowId(TimelineRowScope Scope, Guid OwnerId, AnimationProperty Property,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TextRangeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] SubtitleAnimationState State = SubtitleAnimationState.NORMAL);
