using System.Collections.Immutable;

namespace AegiNext.Core.Presets;

/// <summary>Original font bytes, standard file names, and lowercase characters from SHA to 256; no reference to the source project directory is made.</summary>
public sealed record EmbeddedSubtitleFont(string FileName, string Sha256, ImmutableArray<byte> Data);
