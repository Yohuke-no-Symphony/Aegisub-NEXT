using Avalonia;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;
using Avalonia.Utilities;

namespace AegiNext.Desktop.Controls;

/// <summary>For code input, share native text layouts, theme colors, selections, and pre-edited styles of the input method.</summary>
public abstract class SyntaxTextPresenter : TextPresenter
{
    private const double MACHINE_EPSILON = 2.2204460492503131e-16;
    private Size constraint;
    private static readonly IBrush?[] lightPalette = [null, new SolidColorBrush(Color.Parse("#7C2FA2")),
        new SolidColorBrush(Color.Parse("#185ABD")), new SolidColorBrush(Color.Parse("#A6431C")),
        new SolidColorBrush(Color.Parse("#39721D")), new SolidColorBrush(Color.Parse("#667487")),
        new SolidColorBrush(Color.Parse("#006D83")), new SolidColorBrush(Color.Parse("#8C5A00"))];
    private static readonly IBrush?[] darkPalette = [null, new SolidColorBrush(Color.Parse("#C792EA")),
        new SolidColorBrush(Color.Parse("#82AAFF")), new SolidColorBrush(Color.Parse("#F78C6C")),
        new SolidColorBrush(Color.Parse("#C3E88D")), new SolidColorBrush(Color.Parse("#8392A8")),
        new SolidColorBrush(Color.Parse("#89DDFF")), new SolidColorBrush(Color.Parse("#FFCB6B"))];

    /// <summary>When the theme changes, the syntax colors need to be recreated. This does not affect the editor's source code or selection settings.</summary>
    protected SyntaxTextPresenter()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateTextLayout();
    }

    /// <summary>Generate syntax styles based on keywords, attributes, values, strings, and comments.</summary>
    protected override TextLayout CreateTextLayout()
    {
        if (PasswordChar != default && !RevealPassword)
        {
            return base.CreateTextLayout();
        }

        var source = Text ?? string.Empty;
        var preedit = PreeditText;
        var composing = !string.IsNullOrEmpty(preedit);
        if (!string.IsNullOrEmpty(preedit))
        {
            source = source.Insert(Math.Clamp(CaretIndex, 0, source.Length), preedit);
        }

        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var styles = new List<ValueSpan<TextRunProperties>>();
        var selectionStart = Math.Min(SelectionStart, SelectionEnd);
        var selectionEnd = Math.Max(SelectionStart, SelectionEnd);
        var preeditStart = Math.Clamp(CaretIndex, 0, source.Length);
        var preeditEnd = preeditStart + (preedit?.Length ?? 0);
        foreach (var token in Tokenize(source))
        {
            var start = token.Start;
            var end = start + token.Length;
            var boundaries = new[] { start, Math.Clamp(selectionStart, start, end), Math.Clamp(selectionEnd, start, end),
                Math.Clamp(preeditStart, start, end), Math.Clamp(preeditEnd, start, end), end }.Distinct().Order().ToArray();
            for (var index = 0; index < boundaries.Length - 1; index++)
            {
                var spanStart = boundaries[index];
                var inPreedit = spanStart >= preeditStart && spanStart < preeditEnd;
                var selected = !composing && ShowSelectionHighlight && spanStart >= selectionStart && spanStart < selectionEnd;
                var brush = inPreedit ? Foreground : selected && SelectionForegroundBrush is not null
                    ? SelectionForegroundBrush : TokenBrush(token.Kind);
                styles.Add(new(spanStart, boundaries[index + 1] - spanStart,
                    new GenericTextRunProperties(typeface, FontSize, inPreedit ? TextDecorations.Underline : null,
                        foregroundBrush: brush, fontFeatures: FontFeatures)));
            }
        }

        var defaultProperties = new GenericTextRunProperties(typeface, FontSize, foregroundBrush: Foreground, fontFeatures: FontFeatures);
        var paragraphs = new GenericTextParagraphProperties(FlowDirection, TextAlignment, true, false,
            defaultProperties, TextWrapping, LineHeight, 0, LetterSpacing);
        return new(new SyntaxTextSource(source, defaultProperties, styles), paragraphs,
            maxWidth: constraint.Width > 0 ? constraint.Width : double.PositiveInfinity,
            maxHeight: constraint.Height > 0 ? constraint.Height : double.PositiveInfinity);
    }

    /// <summary>Retain the native text presenter to measure and record the constraints of this round of layout.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        constraint = availableSize;
        return base.MeasureOverride(availableSize);
    }

    /// <summary>Maintaining the color and text alignment with the cursor's geometry during layout changes.</summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        if (!AreClose(constraint.Width, finalSize.Width))
        {
            constraint = new(Math.Ceiling(finalSize.Width), double.PositiveInfinity);
        }

        return result;
    }

    private protected abstract IReadOnlyList<SyntaxToken> Tokenize(string source);

    private static bool AreClose(double left, double right)
    {
        if (left == right)
        {
            return true;
        }

        var tolerance = (Math.Abs(left) + Math.Abs(right) + 10) * MACHINE_EPSILON;
        var delta = left - right;
        return -tolerance < delta && delta < tolerance;
    }

    private IBrush? TokenBrush(SyntaxTokenKind kind)
    {
        var palette = ActualThemeVariant == ThemeVariant.Dark ? darkPalette : lightPalette;
        return palette[(int)kind] ?? Foreground;
    }
}
