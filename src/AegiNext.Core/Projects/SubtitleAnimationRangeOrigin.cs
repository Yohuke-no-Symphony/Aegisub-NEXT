namespace AegiNext.Core.Projects;

/// <summary>The script provides a reliable source for generating text ranges. Templates, scopes, parent ranges, and grouping definitions are retained so that they can be re-applied with precision.</summary>
public sealed record SubtitleAnimationRangeOrigin(string EffectId, string ScopeName, Guid? ParentRangeId, string UnitDefinition);
