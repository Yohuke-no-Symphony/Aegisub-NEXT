namespace AegiNext.Core.Media;

/// <summary>
/// Retain the names of sources, including those that are unknown or may be expanded in the future; do not infer HDR based on the depth of the bits.
/// </summary>
public sealed record MediaColorInfo
{
    public string? Range { get; init; }

    public string? Matrix { get; init; }

    public string? Transfer { get; init; }

    public string? Primaries { get; init; }

    public string? ChromaLocation { get; init; }

    public bool IsPq => string.Equals(Transfer, "smpte2084", StringComparison.Ordinal);

    public bool IsHlg => string.Equals(Transfer, "arib-std-b67", StringComparison.Ordinal);
}
