namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定文字草稿、编辑方式与确认时的约束。</summary>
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
}
