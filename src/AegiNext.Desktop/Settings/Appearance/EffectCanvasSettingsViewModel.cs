using System.Globalization;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Settings.Appearance;

/// <summary>Keeps canvas colors, spacing and visibility as a single, explicitly applied draft.</summary>
public sealed class EffectCanvasSettingsViewModel : ObservableObject
{
    private EffectCanvasPreferences committed;
    private string gridSpacingText = string.Empty;
    private bool showGrid;

    public EffectCanvasSettingsViewModel(EffectCanvasPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.Validate();
        committed = preferences;
        ApplyCommand = new(Apply);
        CancelCommand = new(() => Load(committed));
        ResetCommand = new(() => Load(new()));
        BackgroundDraft.Changed += OnColorChanged;
        GridDraft.Changed += OnColorChanged;
        Load(preferences);
    }

    public event EventHandler<EffectCanvasPreferences>? Changed;
    public RelayCommand ApplyCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ResetCommand { get; }
    public ColorDraft BackgroundDraft { get; } = new() { IsAlphaEnabled = false };
    public ColorDraft GridDraft { get; } = new() { IsAlphaEnabled = false };
    public bool HasChanges => ShowGrid != committed.ShowGrid || GridSpacingText != Format(committed.GridSpacing) ||
        HasColorChange(BackgroundDraft, committed.BackgroundColor) || HasColorChange(GridDraft, committed.GridColor);
    public string? Error => TryReadSpacing(out _) ? null : Localization.Get("Settings.EffectCanvasGridSpacingInvalid");

    public bool ShowGrid
    {
        get => showGrid;
        set
        {
            if (SetProperty(ref showGrid, value))
            {
                OnPropertyChanged(nameof(HasChanges));
            }
        }
    }

    public string GridSpacingText
    {
        get => gridSpacingText;
        set
        {
            if (SetProperty(ref gridSpacingText, value))
            {
                OnPropertyChanged(nameof(HasChanges));
                OnPropertyChanged(nameof(Error));
            }
        }
    }

    public void RestoreSpacing() => GridSpacingText = Format(committed.GridSpacing);

    public void UpdatePreferences(EffectCanvasPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.Validate();
        if (committed == preferences)
        {
            return;
        }
        if (!HasColorChange(BackgroundDraft, committed.BackgroundColor))
        {
            BackgroundDraft.Load(Parse(preferences.BackgroundColor));
        }
        if (!HasColorChange(GridDraft, committed.GridColor))
        {
            GridDraft.Load(Parse(preferences.GridColor));
        }
        if (ShowGrid == committed.ShowGrid)
        {
            ShowGrid = preferences.ShowGrid;
        }
        if (GridSpacingText == Format(committed.GridSpacing))
        {
            GridSpacingText = Format(preferences.GridSpacing);
        }
        committed = preferences;
        OnPropertyChanged(nameof(HasChanges));
    }

    public void RefreshLanguage()
    {
        BackgroundDraft.RefreshLanguage();
        GridDraft.RefreshLanguage();
        OnPropertyChanged(nameof(Error));
    }

    private void Apply()
    {
        if (!TryReadSpacing(out var spacing) || !BackgroundDraft.TryCommit(out var background) || !GridDraft.TryCommit(out var grid))
        {
            return;
        }
        var next = new EffectCanvasPreferences
        {
            BackgroundColor = ColorHexCodec.Format(background, false),
            GridColor = ColorHexCodec.Format(grid, false),
            ShowGrid = ShowGrid,
            GridSpacing = spacing
        };
        var changed = next != committed;
        committed = next;
        Load(next);
        if (changed)
        {
            Changed?.Invoke(this, next);
        }
    }

    private void Load(EffectCanvasPreferences preferences)
    {
        BackgroundDraft.Load(Parse(preferences.BackgroundColor));
        GridDraft.Load(Parse(preferences.GridColor));
        ShowGrid = preferences.ShowGrid;
        GridSpacingText = Format(preferences.GridSpacing);
        OnPropertyChanged(nameof(HasChanges));
    }

    private void OnColorChanged(object? sender, EventArgs args) => OnPropertyChanged(nameof(HasChanges));

    private bool TryReadSpacing(out int spacing) =>
        int.TryParse(GridSpacingText, NumberStyles.Integer, CultureInfo.CurrentCulture, out spacing) && spacing > 0;

    private static string Format(int value) => value.ToString(CultureInfo.CurrentCulture);

    private static bool HasColorChange(ColorDraft draft, string original) =>
        draft.IsDirty || !string.Equals(draft.HexText, original, StringComparison.OrdinalIgnoreCase);

    private static SceneColor Parse(string text) => ColorHexCodec.TryParse(text, 1, false, out var color)
        ? color : throw new InvalidDataException("Invalid effect canvas color.");
}
