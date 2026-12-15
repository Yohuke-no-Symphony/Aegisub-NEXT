namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Specify the draft of the text and the editing method, as well as the constraints during confirmation.</summary>
public record InputStringMessageBoxArgs : MessageBoxInputArgs
{
    public string Value { get; init; } = string.Empty;
    public bool UseTextArea { get; init; }
    public bool UseCodeEditor { get; init; }
    public int? MaxLength { get; init; }
    public bool Trim { get; init; }
    public bool RejectBlank { get; init; }
    public bool RejectControlCharacters { get; init; }
    public bool SelectInitialValue { get; init; } = true;

    /// <summary>The text returned during validation confirmation. The callback can be called repeatedly when changes occur and when attempts to confirm are made.</summary>
    public Func<string, bool>? OnValidation { get; init; }

    internal string ValidationErrorKey { get; init; } = "Workbench.TextInputInvalid";
}
