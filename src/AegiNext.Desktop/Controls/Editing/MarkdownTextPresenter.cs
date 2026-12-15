namespace AegiNext.Desktop.Controls;

/// <summary>Color the Markdown source code in the native text input.</summary>
public sealed class MarkdownTextPresenter : SyntaxTextPresenter
{
    private protected override IReadOnlyList<SyntaxToken> Tokenize(string source) => MarkdownSyntax.Tokenize(source);
}
