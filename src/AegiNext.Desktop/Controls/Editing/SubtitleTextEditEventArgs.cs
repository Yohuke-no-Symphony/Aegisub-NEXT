namespace AegiNext.Desktop.Controls;

/// <summary>The grapheme committed by the Rich Text Control is replaced with a secure text. The business transaction is handled by the consumer side.</summary>
public sealed class SubtitleTextEditEventArgs(int start, int length, string replacement) : EventArgs
{
    public int Start { get; } = start;
    public int Length { get; } = length;
    public string Replacement { get; } = replacement;
    public bool Cancel { get; set; }
}
