using AegiNext.Core.Effects;

namespace AegiNext.Desktop.Controls;

/// <summary>为特效脚本提供词法颜色，保留共享原生文本输入与布局行为。</summary>
public sealed class EffectScriptTextPresenter : SyntaxTextPresenter
{
    private protected override IReadOnlyList<SyntaxToken> Tokenize(string source)
    {
        return EffectScriptLanguage.Tokenize(source).Select(token => new SyntaxToken(token.Start, token.Length, token.Kind switch
        {
            EffectScriptSyntaxKind.KEYWORD => SyntaxTokenKind.KEYWORD,
            EffectScriptSyntaxKind.PROPERTY => SyntaxTokenKind.PROPERTY,
            EffectScriptSyntaxKind.NUMBER => SyntaxTokenKind.NUMBER,
            EffectScriptSyntaxKind.STRING => SyntaxTokenKind.STRING,
            EffectScriptSyntaxKind.COMMENT => SyntaxTokenKind.COMMENT,
            EffectScriptSyntaxKind.FUNCTION => SyntaxTokenKind.FUNCTION,
            EffectScriptSyntaxKind.INTERPOLATION => SyntaxTokenKind.INTERPOLATION,
            _ => SyntaxTokenKind.TEXT
        })).ToArray();
    }
}
