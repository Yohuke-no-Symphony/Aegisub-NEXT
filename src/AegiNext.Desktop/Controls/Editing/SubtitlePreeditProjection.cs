using System.Globalization;
using AegiNext.Application;
using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Controls;

internal sealed record SubtitlePreeditProjection(SubtitleLine Line, int Start, int Length, int Caret)
{
    internal static SubtitlePreeditProjection Create(SubtitleLine line, int selectionStart, int selectionEnd,
        string preedit, int cursor, SubtitleInsertionStyle? insertionStyle = null)
    {
        var start = Math.Min(selectionStart, selectionEnd);
        var length = Math.Abs(selectionEnd - selectionStart);
        var projected = ProjectEditingOperations.ReplaceSubtitleTextRange(line, start, length, preedit, insertionStyle);
        var boundaries = StringInfo.ParseCombiningCharacters(projected.Text).Append(projected.Text.Length).ToArray();
        var normalizedStart = boundaries.LastOrDefault(value => value <= start);
        var normalizedEnd = boundaries.FirstOrDefault(value => value >= start + preedit.Length, projected.Text.Length);
        var caret = boundaries.LastOrDefault(value => value <= start + Math.Clamp(cursor, 0, preedit.Length));
        return new(projected, normalizedStart, normalizedEnd - normalizedStart, caret);
    }
}
