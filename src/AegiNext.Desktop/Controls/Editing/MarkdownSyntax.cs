using System.Text.RegularExpressions;

namespace AegiNext.Desktop.Controls;

internal static class MarkdownSyntax
{
    private static readonly Regex markup = new(
        @"(?<escape>\\[^\p{L}\p{N}\s])|" +
        @"(?<heading>^ {0,3}#{1,6}(?:[ \t].*|$))|" +
        @"(?<rule>^ {0,3}(?:(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,}|=+)[ \t]*$)|" +
        @"(?<marker>^ {0,3}(?:>[ \t]?|(?:[-+*]|[0-9]{1,9}[.)])[ \t]+))|" +
        @"(?<code>\x60+[^\x60]+\x60+)|" +
        @"(?<link>!?\[[^\]]*\](?:\([^)]*\)|\[[^\]]*\])|<https?://[^ >]+>)|" +
        @"(?<emphasis>\*\*[^*]+\*\*|__[^_]+__|\*[^*]+\*|_[^_]+_|~~[^~]+~~)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static IReadOnlyList<SyntaxToken> Tokenize(string source)
    {
        var tokens = new List<SyntaxToken>();
        var openFence = '\0';
        var openFenceLength = 0;
        var start = 0;
        while (start < source.Length)
        {
            var remainder = source.AsSpan(start);
            var length = remainder.IndexOfAny('\r', '\n');
            if (length < 0)
            {
                length = remainder.Length;
            }

            var line = remainder[..length];
            var trimmed = line.TrimStart(' ');
            var fence = trimmed.IsEmpty ? '\0' : trimmed[0];
            var fenceLength = line.Length - trimmed.Length <= 3 && fence is '\u0060' or '~'
                ? CountPrefix(trimmed, fence) : 0;
            if (openFenceLength != 0)
            {
                AddToken(tokens, start, length, SyntaxTokenKind.STRING);
                if (fence == openFence && fenceLength >= openFenceLength && trimmed[fenceLength..].Trim().IsEmpty)
                {
                    openFenceLength = 0;
                }
            }
            else if (fenceLength >= 3 && (fence != '\u0060' || !trimmed[fenceLength..].Contains(fence)))
            {
                openFence = fence;
                openFenceLength = fenceLength;
                AddToken(tokens, start, length, SyntaxTokenKind.STRING);
            }
            else
            {
                TokenizeLine(source, start, length, tokens);
            }

            start += length;
            if (start < source.Length)
            {
                var newlineLength = source[start] == '\r' && start + 1 < source.Length && source[start + 1] == '\n' ? 2 : 1;
                tokens.Add(new(start, newlineLength, SyntaxTokenKind.TEXT));
                start += newlineLength;
            }
        }
        return tokens;
    }

    private static void TokenizeLine(string source, int start, int length, List<SyntaxToken> tokens)
    {
        var position = start;
        for (var match = markup.Match(source, start, length); match.Success; match = match.NextMatch())
        {
            AddToken(tokens, position, match.Index - position, SyntaxTokenKind.TEXT);
            var kind = match.Groups["heading"].Success || match.Groups["rule"].Success ? SyntaxTokenKind.KEYWORD :
                match.Groups["marker"].Success ? SyntaxTokenKind.PROPERTY :
                match.Groups["code"].Success ? SyntaxTokenKind.STRING :
                match.Groups["link"].Success ? SyntaxTokenKind.FUNCTION :
                match.Groups["emphasis"].Success ? SyntaxTokenKind.INTERPOLATION : SyntaxTokenKind.TEXT;
            tokens.Add(new(match.Index, match.Length, kind));
            position = match.Index + match.Length;
        }
        AddToken(tokens, position, start + length - position, SyntaxTokenKind.TEXT);
    }

    private static int CountPrefix(ReadOnlySpan<char> source, char marker)
    {
        var length = 0;
        while (length < source.Length && source[length] == marker)
        {
            length++;
        }
        return length;
    }

    private static void AddToken(List<SyntaxToken> tokens, int start, int length, SyntaxTokenKind kind)
    {
        if (length > 0)
        {
            tokens.Add(new(start, length, kind));
        }
    }
}
