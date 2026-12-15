using System.Collections.Immutable;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;

namespace AegiNext.Application.Presets;

/// <summary>The captured style parameters and optional complete project font families; non-empty font families and styles are saved as a single library item.</summary>
public sealed record CapturedSubtitleStyle(SubtitleStylePreset Preset, ImmutableArray<FontFamilyBundle> FontFamilies);
