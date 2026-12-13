using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Controls.MessageBox;

internal sealed class ColorSwatch(InputColorMessageBoxViewModel owner, SceneColor? color, int? slot = null) : ObservableObject
{
    private bool isSelected;

    public InputColorMessageBoxViewModel Owner => owner;
    public SceneColor? Value { get; } = color;
    public int? Slot { get; } = slot;
    public bool IsEmpty => Value is null;
    public string? Hex { get; } = color is { } value ? ColorHexCodec.Format(value, value.Alpha < 1) : null;
    public IBrush Background { get; } = color is { } fill
        ? new SolidColorBrush(SceneColorConversion.ToColor(fill)) : Brushes.Transparent;
    public IBrush CheckBrush { get; } = color is { } rgb && 0.2126 * rgb.Red + 0.7152 * rgb.Green + 0.0722 * rgb.Blue > 0.179
        ? Brushes.Black : Brushes.White;

    public bool IsSelected
    {
        get => isSelected;
        internal set => SetProperty(ref isSelected, value);
    }
}
