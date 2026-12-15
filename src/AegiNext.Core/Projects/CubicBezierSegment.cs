namespace AegiNext.Core.Projects;

/// <summary>The three Bezier curves, starting from the end of the previous segment.</summary>
public sealed record CubicBezierSegment(ScenePoint Control1, ScenePoint Control2, ScenePoint End);
