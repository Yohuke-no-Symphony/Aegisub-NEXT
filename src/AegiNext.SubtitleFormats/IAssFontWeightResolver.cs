using AegiNext.Core.Projects;

namespace AegiNext.SubtitleFormats;

/// <summary>Find actual existing named variant styles for the ASS word weight request. Do not create or approximate variant identities.</summary>
public interface IAssFontWeightResolver
{
    /// <summary>Returns true if the variant matches exactly in terms of family, font weight, width, and italicization characteristics; returns null if no matches are found.</summary>
    SubtitleFontVariant? ResolveVariant(string fontFamily, int weight, int width, bool italic);
}
