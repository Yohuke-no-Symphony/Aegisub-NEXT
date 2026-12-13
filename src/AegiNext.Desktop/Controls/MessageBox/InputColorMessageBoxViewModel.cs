using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Controls.MessageBox;

internal sealed class InputColorMessageBoxViewModel : MessageBoxInputViewModel
{
    private static readonly string[] basicColors =
    [
        "#FFFFFF", "#FFD2D6", "#FFDDBC", "#FFEBAC", "#D5E6AB", "#A9E3D8", "#B6E4F6", "#BFD6FF", "#D8C6F2", "#F5C2E2",
        "#9199A5", "#D67986", "#E09A66", "#E8BD4B", "#A7AA65", "#62B4A4", "#78AAC0", "#6C9BDD", "#B193D1", "#D76FAF",
        "#4B5563", "#FF426B", "#FF843C", "#FFCA16", "#83CB26", "#00C5A3", "#00B4ED", "#326BFF", "#9857FF", "#F431AD",
        "#000000", "#C23347", "#C45B22", "#B18414", "#548638", "#138372", "#177EA5", "#305CBC", "#7046AB", "#AB387F"
    ];

    private readonly InputColorMessageBoxArgs args;
    private string? saveError;
    private bool saving;

    internal InputColorMessageBoxViewModel(InputColorMessageBoxArgs args) : base(args)
    {
        this.args = args;
        Draft = new(args.Value, args.IsAlphaEnabled);
        OriginalHsv = Draft.Hsv;
        BasicColors = basicColors.Select(hex => CreateSwatch(SceneColorConversion.FromColor(Color.Parse(hex)))).ToArray();
        SelectCommand = new(Select);
        RestoreCommand = new(() => Draft.SetValue(args.Value));
        SaveCommand = new(swatch => UpdateSlotAsync(swatch, clear: false), CanSave);
        ClearCommand = new(swatch => UpdateSlotAsync(swatch, clear: true), swatch => !saving && swatch?.Value is not null);
        ApplyPalette(args.Palette);
        RefreshSelection();
        Draft.Changed += RefreshSelection;
    }

    public ColorPickerDraft Draft { get; }
    public HsvColor OriginalHsv { get; }
    public IReadOnlyList<ColorSwatch> BasicColors { get; }
    public IReadOnlyList<ColorSwatch> RecentColors { get; private set; } = [];
    public IReadOnlyList<ColorSwatch> SavedColors { get; private set; } = [];
    public bool HasRecentColors => RecentColors.Count > 0;
    public bool HasSlots => args.SaveSlotAsync is not null;
    public RelayCommand<ColorSwatch> SelectCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public AsyncRelayCommand<ColorSwatch> SaveCommand { get; }
    public AsyncRelayCommand<ColorSwatch> ClearCommand { get; }
    public override string? Error => Draft.ErrorKey is { } key ? Localization.Get(key) :
        saveError is null ? null : Localization.Format("ColorPicker.SaveFailed", saveError);
    protected override bool CanConfirm => Draft.ErrorKey is null && !saving;
    internal Task PendingChanges => Task.WhenAll(SaveCommand.ExecutionTask ?? Task.CompletedTask,
        ClearCommand.ExecutionTask ?? Task.CompletedTask);

    protected override MessageBoxResult CreateResult(MessageBoxAction action) =>
        new InputColorMessageBoxResult(action, action == MessageBoxAction.OK && CanConfirm ? Draft.Value : null);

    private ColorSwatch CreateSwatch(SceneColor? color, int? index = null)
    {
        if (color is { } value && !Draft.IsAlphaEnabled)
        {
            color = value with { Alpha = args.Value.Alpha };
        }
        return new(this, color, index);
    }

    private void ApplyPalette(ColorPalette palette)
    {
        RecentColors = palette.Recent.Select(color => CreateSwatch(color))
            .DistinctBy(item => item.Hex).Take(ColorPalette.COLUMNS).ToArray();
        SavedColors = Enumerable.Range(0, ColorPalette.SLOT_COUNT)
            .Select(index => CreateSwatch(palette.Saved.ElementAtOrDefault(index), index)).ToArray();
        OnPropertyChanged(nameof(RecentColors));
        OnPropertyChanged(nameof(HasRecentColors));
        OnPropertyChanged(nameof(SavedColors));
    }

    private void RefreshSelection()
    {
        var current = ColorHexCodec.Format(Draft.Value, Draft.Value.Alpha < 1);
        foreach (var swatch in BasicColors.Concat(RecentColors).Concat(SavedColors))
        {
            swatch.IsSelected = Draft.ErrorKey is null && swatch.Hex == current;
        }
        RefreshCommands();
    }

    private void RefreshCommands()
    {
        RefreshValidation();
        SaveCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
    }

    private void Select(ColorSwatch? swatch)
    {
        if (swatch?.Value is { } color)
        {
            Draft.SetValue(color);
        }
    }

    private bool CanSave(ColorSwatch? swatch) => swatch?.Slot is not null && CanConfirm;

    private async Task UpdateSlotAsync(ColorSwatch? swatch, bool clear)
    {
        if (saving || swatch?.Slot is not { } slot || args.SaveSlotAsync is null || !clear && !CanConfirm)
        {
            return;
        }
        SceneColor? color = clear ? null : Draft.Value;

        saving = true;
        saveError = null;
        RefreshCommands();
        try
        {
            ApplyPalette(await args.SaveSlotAsync(slot, color));
        }
        catch (Exception error)
        {
            saveError = error.Message;
        }
        finally
        {
            saving = false;
            RefreshSelection();
        }
    }
}
