using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Core.Presets;

/// <summary>Subtitle styles that can be migrated across projects; The Style does not hold any project-specific font identifiers, and the fonts are carried separately by the exchange packages and private font libraries.</summary>
public sealed record SubtitleStylePreset(Guid Id, string Name, SubtitleStyle Style, TimingPostProcessorOptions? TimingPostProcessor = null);
