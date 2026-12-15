using AegiNext.Core.Timing;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Workspace;

/// <summary>A fixed layer and partial animation moment, which can be edited using either attributes or gestures.</summary>
internal sealed record AnimationEditTarget(Guid LayerId, MediaTime LocalTime, bool IsKeyframe, AnimationTrackTarget? Target = null);
