using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>The position of the layout reference in project pixels, the local axis, and the ink boundary; blank spaces use the logical boundaries of the renderer.</summary>
public sealed record SubtitlePlacementMetrics(ScenePoint BasePosition, ScenePoint Pivot, ScenePoint BoundsOrigin, ScenePoint BoundsSize);
