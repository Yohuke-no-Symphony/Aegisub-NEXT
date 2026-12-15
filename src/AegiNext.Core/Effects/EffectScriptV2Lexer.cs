using System.Text;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Effects;

internal static class EffectScriptV2Lexer
{
    internal static string StripComment(string text, int line)
    {
        var quoted = false;
        var escaped = false;
        var opening = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (character == '\\')
                {
                    escaped = true;
                }
                else if (character == '"')
                {
                    quoted = false;
                }
            }
            else if (character == '#')
            {
                return text[..index];
            }
            else if (character == '"')
            {
                quoted = true;
                opening = index;
            }
        }
        if (quoted)
        {
            throw new EffectScriptException("A string must close on the same source line. Use an escape for a line break.", line, opening + 1);
        }
        return text;
    }

    internal static string ReadString(string text, ref int offset, int line, int column)
    {
        var start = offset;
        if (offset >= text.Length || text[offset] != '"')
        {
            throw new EffectScriptException("The separator for \"split\" must be a string enclosed in double quotes.", line, column + offset);
        }
        var value = new StringBuilder();
        for (offset++; offset < text.Length; offset++)
        {
            var character = text[offset];
            if (character == '\\')
            {
                if (++offset >= text.Length)
                {
                    break;
                }
                value.Append(text[offset] switch
                {
                    '"' => '"',
                    '\\' => '\\',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => throw new EffectScriptException("Supported string escapes represent double quotes, backslashes, newlines, carriage returns, or tabs.", line, column + offset)
                });
            }
            else if (character == '"')
            {
                offset++;
                try
                {
                    var decoded = value.ToString();
                    ProjectValidator.ValidateText(decoded);
                    if (decoded.Length == 0)
                    {
                        throw new EffectScriptException("The split delimiter cannot be empty.", line, column + start);
                    }
                    return decoded;
                }
                catch (InvalidDataException error)
                {
                    throw new EffectScriptException("The string escape or Unicode format is invalid.", line, column + start, error);
                }
            }
            else if (character < ' ')
            {
                throw new EffectScriptException("Control characters in strings must be represented using supported escape sequences.", line, column + offset);
            }
            else
            {
                value.Append(character);
            }
        }
        throw new EffectScriptException("The string is missing a closing double quote.", line, column + start);
    }

    internal static void SkipWhitespace(string text, ref int offset)
    {
        while (offset < text.Length && char.IsWhiteSpace(text[offset]))
        {
            offset++;
        }
    }
}
