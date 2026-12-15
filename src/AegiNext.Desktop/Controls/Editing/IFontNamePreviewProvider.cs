using AegiNext.Rendering.Fonts;

namespace AegiNext.Desktop.Controls;

/// <summary>The menu names are rendered using the actual font in an asynchronous manner; the control does not hold a font directory or disk cache.</summary>
public interface IFontNamePreviewProvider
{
    /// <summary>Obtain the transparent text mask. If the font is not available, return a null value. This prevents the effect from only affecting the current caller.</summary>
    ValueTask<FontNamePreview?> GetPreviewAsync(FontNamePreviewRequest request, CancellationToken cancellationToken);
}
