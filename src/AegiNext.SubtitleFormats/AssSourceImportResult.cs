namespace AegiNext.SubtitleFormats;

/// <summary>The valid source canvas size for ASS, as well as the complete import results, are provided. The missing PlayRes axis values will use default sizes and be reported in the results.</summary>
/// <param name="Width">Effective source canvas width.</param>
/// <param name="Height">Effective source canvas height.</param>
/// <param name="Result">Keep the results of subtitle, mask, animation, and conversion diagnostics.</param>
public sealed record AssSourceImportResult(int Width, int Height, AssImportResult Result);
