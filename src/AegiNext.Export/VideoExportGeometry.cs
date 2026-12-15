namespace AegiNext.Export;

/// <summary>The actual encoding size of the image and the extra edges reported by the encoder; these extra edges are retained in the output pixels, and do not indicate trimming.</summary>
public sealed record VideoExportGeometry(int Width, int Height, int PaddingTop = 0, int PaddingBottom = 0,
    int PaddingLeft = 0, int PaddingRight = 0);
