using AegiNext.Application.Workspace;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Settings.Colors;

internal sealed class ColorPaletteStore(WorkspaceStateStore<DesktopGlobalWorkspaceState> workspace)
{
    internal async Task<ColorPalette> ReadAsync(CancellationToken token) =>
        (await workspace.ReadAsync(token).ConfigureAwait(false))?.ColorPalette ?? new();

    internal Task<ColorPalette> SaveSlotAsync(int index, SceneColor? color) =>
        UpdateAsync(palette => palette.SetSlot(index, color));

    internal Task RememberAsync(SceneColor color) => UpdateAsync(palette => palette.Remember(color));

    private async Task<ColorPalette> UpdateAsync(Func<ColorPalette, ColorPalette> update)
    {
        var saved = await workspace.UpdateAsync(state => state with
        {
            ColorPalette = update(state.ColorPalette ?? new())
        }).ConfigureAwait(false);
        return saved.ColorPalette!;
    }
}
