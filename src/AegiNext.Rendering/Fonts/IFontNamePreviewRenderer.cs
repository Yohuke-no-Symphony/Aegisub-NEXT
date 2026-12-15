namespace AegiNext.Rendering.Fonts;

/// <summary>The precise font preview is processed in the background. No other fonts will be returned in case the desired font is not available.</summary>
public interface IFontNamePreviewRenderer
{
    /// <summary>The real fonts used for this preview are enabled. It is the responsibility of the caller to release them once they are no longer needed. If an accurate determination cannot be made, null will be returned.</summary>
    IFontNamePreviewFace? Resolve(FontNamePreviewRequest request, CancellationToken token);
}
