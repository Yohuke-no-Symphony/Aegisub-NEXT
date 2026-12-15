using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Result of creating graphic clips; newly added adjacent tracks and clips belong to the same snapshot transaction.</summary>
public sealed record GraphicClipCreationResult(ProjectDocument Document, Guid ClipId, Guid TrackId, Guid? CreatedTrackId);
