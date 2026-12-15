namespace AegiNext.Desktop.I18n;

/// <summary>The language resources that were excluded from the records, along with the reasons for their exclusion, are listed here.</summary>
public sealed record LocalizationDiagnostic(string FilePath, string Message);
