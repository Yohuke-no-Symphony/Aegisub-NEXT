using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定初始颜色、透明度编辑和可选的共享色板。</summary>
public sealed record InputColorMessageBoxArgs : MessageBoxInputArgs
{
    public SceneColor Value { get; init; } = SceneColor.White;
    public bool IsAlphaEnabled { get; init; } = true;
    public ColorPalette Palette { get; init; } = new();

    /// <summary>立即更新指定存色格并返回最新色板。颜色为空时清空该格。</summary>
    public Func<int, SceneColor?, Task<ColorPalette>>? SaveSlotAsync { get; init; }
}
