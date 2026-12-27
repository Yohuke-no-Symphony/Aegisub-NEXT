using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace AegiNext.Core.Effects;

/// <summary>Reads and writes the same v3 expressions used by the script compiler.</summary>
public static class EffectScriptFormula
{
    public static ImmutableArray<EffectScriptFormulaSlot> GetSlots(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return EffectScriptV3Parser.GetSlots(line);
    }

    public static EffectScriptExpression Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > EffectScriptParser.MAXIMUM_SOURCE_CHARACTERS || source.Contains('\n'))
        {
            throw new EffectScriptException("A formula must fit on one script line.", 1);
        }

        try
        {
            return EffectScriptExpressionParser.Parse(source, 1, 1);
        }
        catch (Exception error) when (error is JsonException or OverflowException or InvalidDataException or DivideByZeroException or InvalidOperationException)
        {
            throw new EffectScriptException(error.Message, 1, innerException: error);
        }
    }

    /// <summary>Checks symbols and units without evaluating a potentially inactive branch.</summary>
    public static EffectScriptExpression Validate(string source, IReadOnlyDictionary<string, EffectScriptParameterKind> symbols,
        EffectScriptParameterKind? expected = null)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        var expression = Parse(source);
        var kind = EffectScriptExpressionEvaluator.Infer(expression, symbols);
        if (expected is { } required && required != kind)
        {
            throw new EffectScriptException($"Expected {required} but got {kind}.", expression.Line, expression.Column);
        }
        return expression;
    }

    public static string Format(EffectScriptExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        EffectScriptExpressionParser.ValidateDepth(expression);
        var output = new StringBuilder();
        Write(expression, output, 0);
        return output.ToString();
    }

    private static void Write(EffectScriptExpression expression, StringBuilder output, int minimum)
    {
        var arguments = expression.Arguments;
        switch (expression.Kind)
        {
            case EffectScriptExpressionKind.BINARY when arguments.Length == 2:
                var precedence = EffectScriptExpressionParser.Precedence(expression.Text);
                if (precedence == 0)
                {
                    throw new EffectScriptException("Unknown operator.", expression.Line, expression.Column);
                }
                var wrap = precedence < minimum;
                if (wrap)
                {
                    output.Append('(');
                }
                Write(arguments[0], output, precedence);
                output.Append(' ').Append(expression.Text).Append(' ');
                // The parser associates equal-precedence operators to the left, including division and subtraction.
                Write(arguments[1], output, precedence + 1);
                if (wrap)
                {
                    output.Append(')');
                }
                break;
            case EffectScriptExpressionKind.UNARY when arguments.Length == 1 && expression.Text is "+" or "-" or "not":
                output.Append(expression.Text == "not" ? "not " : expression.Text);
                Write(arguments[0], output, 7);
                break;
            case EffectScriptExpressionKind.CALL:
                output.Append(expression.Text).Append('(');
                for (var index = 0; index < arguments.Length; index++)
                {
                    if (index > 0)
                    {
                        output.Append(", ");
                    }
                    Write(arguments[index], output, 0);
                }
                output.Append(')');
                break;
            case EffectScriptExpressionKind.LITERAL when arguments.IsEmpty:
            case EffectScriptExpressionKind.NAME when arguments.IsEmpty:
                // The original token retains the unit, escapes and rational precision that a projected decimal may lose.
                output.Append(expression.Text);
                break;
            default:
                throw new EffectScriptException("Invalid expression tree.", expression.Line, expression.Column);
        }
    }
}
