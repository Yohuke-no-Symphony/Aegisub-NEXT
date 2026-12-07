using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

internal sealed record EffectScriptLanguageContext(bool VersionTwo, bool HasHeader, bool HasShortClip, string? Block,
    IReadOnlySet<string> ScopeFields, bool ScopeHasSegments, bool TextRange, SubtitleAnimationState State, bool VersionThree = false);
