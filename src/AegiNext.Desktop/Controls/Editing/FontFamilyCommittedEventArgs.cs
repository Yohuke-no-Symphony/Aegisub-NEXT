namespace AegiNext.Desktop.Controls;

/// <summary>The complete font identity confirmed by the user. The old family event interface remains intact.</summary>
public sealed class FontFamilyCommittedEventArgs : EventArgs
{
    /// <summary>Create a regular family and commit it.</summary>
    public FontFamilyCommittedEventArgs(string familyName) : this(new FontSelection(familyName))
    {
    }

    /// <summary>Create family or system naming variants and commit them.</summary>
    public FontFamilyCommittedEventArgs(FontSelection selection)
    {
        Selection = selection;
    }

    public FontSelection Selection { get; }
    public string FamilyName => Selection.FamilyName;
    public AegiNext.Core.Projects.SubtitleFontVariant? Variant => Selection.Variant;
    public bool IsSystemFont => Selection.IsSystemFont;
}
