namespace AegiNext.SubtitleFormats;

/// <summary>The format loss can be continued to be processed, along with the associated source position and the identification of the affected subtitle or graphic clip.</summary>
public sealed record SubtitleFormatDiagnostic(string Code, string Message, int SourceStart = 0,
    int SourceLength = 0, Guid? SubtitleId = null, Guid? LayerId = null)
{
    /// <summary>Font size conversion determines the corresponding font family for diagnosis.</summary>
    public string? FontFamily { get; init; }
}
