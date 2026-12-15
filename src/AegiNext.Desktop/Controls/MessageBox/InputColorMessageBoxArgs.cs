using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Specify the initial color, transparency settings, and optionally the shared color palette.</summary>
public sealed record InputColorMessageBoxArgs : MessageBoxInputArgs
{
    public SceneColor Value { get; init; } = SceneColor.White;
    public bool IsAlphaEnabled { get; init; } = true;
    public ColorPalette Palette { get; init; } = new();

    /// <summary>Update the specified color palette immediately and return the latest version of the palette. If the color is empty, clear that cell.</summary>
    public Func<int, SceneColor?, Task<ColorPalette>>? SaveSlotAsync { get; init; }
}
