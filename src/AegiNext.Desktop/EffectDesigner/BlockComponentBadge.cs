using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AegiNext.Desktop.EffectDesigner;

internal readonly record struct BlockComponentBadge(string Label, double Width, IBrush Background)
{
    internal const double FONT_SIZE = 11;
    internal const double AXIS_WIDTH = 21;
    private static readonly IBrush coral = new ImmutableSolidColorBrush(Color.Parse("#804F4A"));
    private static readonly IBrush mint = new ImmutableSolidColorBrush(Color.Parse("#296858"));
    private static readonly IBrush blue = new ImmutableSolidColorBrush(Color.Parse("#345E90"));
    private static readonly IBrush neutral = new ImmutableSolidColorBrush(Color.Parse("#505A72"));
    internal static IBrush Ink { get; } = new ImmutableSolidColorBrush(Color.Parse("#DFE7F4"));

    internal static IBrush ParameterFor(Color hue) => new ImmutableSolidColorBrush(Color.FromRgb(
        (byte)(hue.R * .84), (byte)(hue.G * .84), (byte)(hue.B * .84)));

    internal static IBrush ColorFor(string component) => component switch
    {
        "X" or "R" => coral,
        "Y" or "G" => mint,
        "Z" or "B" => blue,
        _ => neutral
    };

    internal Border Create() => new()
    {
        Width = Width,
        Height = 24,
        Background = Background,
        CornerRadius = new CornerRadius(4, 0, 0, 4),
        IsHitTestVisible = false,
        Child = new TextBlock
        {
            Text = Label, Foreground = Ink, FontSize = FONT_SIZE, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(4, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }
    };
}
