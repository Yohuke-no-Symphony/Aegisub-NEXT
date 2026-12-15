namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Specify the field titles, descriptions, and cancel button for the input window.</summary>
public record MessageBoxInputArgs : MessageBoxArgs
{
    public string Label { get; init; } = string.Empty;
    public string Hint { get; init; } = string.Empty;
    public bool ShowCancel { get; init; } = true;
    internal Func<string>? LabelProvider { get; init; }
    internal Func<string>? HintProvider { get; init; }
}
