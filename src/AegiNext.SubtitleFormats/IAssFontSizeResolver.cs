using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>Provide the actual font dimensions used for the layout of the ASS font size conversion.</summary>
public interface IAssFontSizeResolver
{
    /// <summary>Return the ratio of the native em size to the ASS font size. Return null if the measurement cannot be determined.</summary>
    double? ResolveScale(SubtitleStyle style);

    /// <summary>The report indicates whether the preferred font can accommodate this text. If it cannot be checked, null is returned.</summary>
    bool? HasAllGlyphs(SubtitleStyle style, string text) => null;
}
