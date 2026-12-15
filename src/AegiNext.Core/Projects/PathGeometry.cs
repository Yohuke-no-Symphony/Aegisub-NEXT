using System.Collections.Immutable;

namespace AegiNext.Core.Projects;

/// <summary>The cubic Bezier path in the local pixel coordinates; Closed controls the filling and the end point.</summary>
public sealed record PathGeometry(ScenePoint Start, ImmutableArray<CubicBezierSegment> Segments, bool Closed = false);
