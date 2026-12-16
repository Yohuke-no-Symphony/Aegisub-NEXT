using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using AegiNext.Desktop.Controls.Common;

namespace AegiNext.Desktop.Settings.UserData;

/// <summary>Shows the current user data footprint and links the category legend to the segmented bar.</summary>
public sealed partial class UserDataSettingsView : UserControl
{
    private static readonly IReadOnlyDictionary<UserDataCategory, ImmutableSolidColorBrush> palette =
        new Dictionary<UserDataCategory, ImmutableSolidColorBrush>
        {
            [UserDataCategory.SPEECH_MODELS] = new(0xFF5273E8),
            [UserDataCategory.LIBRARY] = new(0xFF9070DF),
            [UserDataCategory.FONTS] = new(0xFF27B4AA),
            [UserDataCategory.CACHE] = new(0xFFF1A13D),
            [UserDataCategory.AUTOMATION] = new(0xFFDB7198),
            [UserDataCategory.SETTINGS] = new(0xFF51A3D8),
            [UserDataCategory.LOGS_AND_BACKUPS] = new(0xFF87B55D),
            [UserDataCategory.OTHER] = new(0xFF8895AB)
        };
    private readonly SegmentedProgressBar bar;
    private readonly ItemsControl rows;

    public static FuncValueConverter<UserDataCategory, IBrush> CategoryBrushConverter { get; } =
        new(category => palette[category]);

    public static FuncValueConverter<IReadOnlyList<UserDataUsageRow>, IReadOnlyList<ProgressSegment>> SegmentsConverter { get; } =
        new(items => items?.Select(row => new ProgressSegment(row.Bytes, palette[row.Category])).ToArray() ?? []);

    /// <summary>Loads the page with a local data context and keeps hover feedback local to this view.</summary>
    public UserDataSettingsView()
    {
        DataContext = null;
        AvaloniaXamlLoader.Load(this);
        bar = this.FindControl<SegmentedProgressBar>("UserDataBar")!;
        rows = this.FindControl<ItemsControl>("UserDataRows")!;
        bar.PropertyChanged += OnBarChanged;
    }

    private void OnBarChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != SegmentedProgressBar.HighlightedIndexProperty)
        {
            return;
        }

        foreach (var container in rows.GetRealizedContainers())
        {
            if (container is ContentPresenter { Child: Border row })
            {
                row.Classes.Set("highlighted", rows.IndexFromContainer(container) == bar.HighlightedIndex);
            }
        }
    }

    private void OnRowEntered(object? sender, PointerEventArgs e)
    {
        if (sender is Border { DataContext: UserDataUsageRow { Bytes: > 0 } row })
        {
            bar.HighlightedIndex = rows.Items.IndexOf(row);
        }
    }

    private void OnRowExited(object? sender, PointerEventArgs e)
    {
        bar.HighlightedIndex = -1;
    }
}
