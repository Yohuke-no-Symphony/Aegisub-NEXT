using AegiNext.Core.Timing;

namespace AegiNext.Core.Projects;

/// <summary>The relative displacement path is determined based on the speed specified by the segment parameter. It isn't a uniform arc length; the Duration refers to the position relative to the starting point of the layer.</summary>
public sealed record MotionPath(PathGeometry Path, MediaTime Duration, bool OrientToPath = false);
