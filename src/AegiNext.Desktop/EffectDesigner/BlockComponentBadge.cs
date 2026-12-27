using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AegiNext.Desktop.EffectDesigner;

internal static class BlockComponentBadge
{
    internal const double WIDTH = 21;
    private static readonly IBrush coral = new ImmutableSolidColorBrush(Color.Parse("#FFAD9D"));
    private static readonly IBrush mint = new ImmutableSolidColorBrush(Color.Parse("#88DEBE"));
    private static readonly IBrush blue = new ImmutableSolidColorBrush(Color.Parse("#9DCBFF"));
    private static readonly IBrush neutral = new ImmutableSolidColorBrush(Color.Parse("#D9DEEB"));
    internal static IBrush Ink { get; } = new ImmutableSolidColorBrush(Color.Parse("#172032"));

    internal static IBrush ColorFor(string component) => component switch
    {
        "X" or "R" => coral,
        "Y" or "G" => mint,
        "Z" or "B" => blue,
        _ => neutral
    };

    internal static Border Create(string component) => new()
    {
        Width = WIDTH,
        Height = 24,
        Background = ColorFor(component),
        CornerRadius = new CornerRadius(4, 0, 0, 4),
        IsHitTestVisible = false,
        Child = new TextBlock
        {
            Text = component, Foreground = Ink, FontSize = 11, FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }
    };
}
