namespace AegiNext.Rendering.Fonts;

/// <summary>The actual fonts, fingerprints, and drawings used in this analysis are all shared across instances. Only one instance can use these resources at a time.</summary>
public interface IFontNamePreviewFace : IDisposable
{
    string Fingerprint { get; }

    /// <summary>Draw transparent glyphs according to the specified name and layout parameters; returns null if no glyphs are available, and does not disguise them as system default fonts.</summary>
    FontNamePreview? Render(FontNamePreviewRequest request, CancellationToken token);
}
