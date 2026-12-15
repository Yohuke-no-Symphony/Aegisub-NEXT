namespace AegiNext.Core.Effects;

/// <summary>Reports a script syntax or semantic error with its source location.</summary>
public sealed class EffectScriptException : FormatException
{
    /// <summary>Creates a diagnostic. A zero line number indicates there is no source location.</summary>
    public EffectScriptException(string message, int line = 0, int column = 1, Exception? innerException = null)
        : base(line > 0 ? $"Line {line}, column {column}: {message}" : message, innerException)
    {
        Line = line;
        Column = column;
    }

    public int Line { get; }
    public int Column { get; }

    /// <summary>Indicates that the diagnostic concerns the subtitle target required by the script.</summary>
    public bool IsSubtitleTargetError { get; private init; }

    internal static EffectScriptException ForSubtitleTarget(string message, int line = 0, int column = 1)
    {
        return new(message, line, column) { IsSubtitleTargetError = true };
    }
}
