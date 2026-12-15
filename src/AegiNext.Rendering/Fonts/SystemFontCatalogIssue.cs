namespace AegiNext.Rendering.Fonts;

/// <summary>The font list that cannot be parsed during the system font enumeration process remains available as alternative options.</summary>
public sealed record SystemFontCatalogIssue(string FamilyName, int StyleIndex, string Message);
