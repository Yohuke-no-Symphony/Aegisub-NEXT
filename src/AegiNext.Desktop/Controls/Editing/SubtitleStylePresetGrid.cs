using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace AegiNext.Desktop.Controls;

internal sealed class SubtitleStylePresetGrid : UniformGrid, INavigableContainer
{
    public SubtitleStylePresetGrid()
    {
        Columns = 2;
    }

    IInputElement? INavigableContainer.GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var index = from is Control control ? Children.IndexOf(control) : -1;
        var next = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => Children.Count - 1,
            NavigationDirection.Next => index + 1,
            NavigationDirection.Previous => index - 1,
            NavigationDirection.Up when index >= 0 => index - Columns,
            NavigationDirection.Down when index >= 0 => index + Columns,
            NavigationDirection.Left when index >= 0 && index % Columns > 0 => index - 1,
            NavigationDirection.Right when index >= 0 && index % Columns < Columns - 1 => index + 1,
            _ => -1
        };

        return next >= 0 && next < Children.Count ? Children[next] : null;
    }
}
