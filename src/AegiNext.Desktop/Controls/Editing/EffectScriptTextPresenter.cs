using AegiNext.Core.Effects;

namespace AegiNext.Desktop.Controls;

/// <summary>Provide lexical colors for the effect scripts, while retaining the shared native text input and layout behavior.</summary>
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
