namespace AegiNext.Desktop.Controls;

/// <summary>在原生文本输入中为 Markdown 源码着色。</summary>
public sealed class MarkdownTextPresenter : SyntaxTextPresenter
{
    private protected override IReadOnlyList<SyntaxToken> Tokenize(string source) => MarkdownSyntax.Tokenize(source);
}
