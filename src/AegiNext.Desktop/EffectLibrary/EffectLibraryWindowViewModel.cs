using System.ComponentModel;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.EffectLibrary.ExportPresets;
using AegiNext.Desktop.EffectLibrary.Styles;
using AegiNext.Desktop.EffectLibrary.Transfer;
using AegiNext.Desktop.EffectLibrary.Voices;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectLibrary;

/// <summary>The effect library navigation and draft compose model do not have project or render resources.</summary>
public sealed class EffectLibraryWindowViewModel : ObservableObject
{
    private int pageIndex;
    private bool navigating;
    private string? loadError;
    private string? backgroundError;
    private string? operationError;
    private string title = Localization.Get("EffectLibrary.Title");

    /// <summary>Create a separate page for materials, with preferences determined by the window host.</summary>
    public EffectLibraryWindowViewModel(WorkbenchPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        preferences.Validate();
        Styles.PropertyChanged += OnPageChanged;
        Effects.PropertyChanged += OnPageChanged;
        ExportPresets.PropertyChanged += OnPageChanged;
        Transfer.PropertyChanged += OnPageChanged;
        Voices.PropertyChanged += OnPageChanged;
    }

    public StyleLibraryViewModel Styles { get; } = new();
    public EffectScriptLibraryViewModel Effects { get; } = new();
    public EffectLibraryTransferViewModel Transfer { get; } = new();
    public VoiceLibraryViewModel Voices { get; } = new();
    public ExportSettingsViewModel ExportPresets { get; } = new();
    public bool IsExportPresetsVisible => CurrentPage == EffectLibraryPage.EXPORT_PRESETS;
    public string Title => title;
    public bool IsNavigationAvailable => !navigating;
    public string? SelectedScriptsLabel => SelectionLabel(Effects.SelectedEffect?.Name, Effects.SelectedIds.Length);
    public string? SelectedPresetsLabel => SelectionLabel(ExportPresets.SelectedPreset?.Name, ExportPresets.SelectedIds.Length);

    private static string? SelectionLabel(string? name, int count) =>
        count > 1 ? Localization.Format("EffectLibrary.SelectedItems", count) : name;

    public bool HasUnsavedTemplates => Styles.IsDirty || Effects.IsDirty || Voices.IsDirty || ExportPresets.IsDirty;
    public bool IsStylesVisible => CurrentPage == EffectLibraryPage.STYLES;
    public bool IsEffectsVisible => CurrentPage == EffectLibraryPage.EFFECTS;
    public bool IsTransferVisible => CurrentPage == EffectLibraryPage.TRANSFER;
    public bool IsVoicesVisible => CurrentPage == EffectLibraryPage.VOICES;
    public string PageTitle => Localization.Get("EffectLibrary." + (CurrentPage switch
    {
        EffectLibraryPage.EXPORT_PRESETS => "ExportPresets",
        EffectLibraryPage.STYLES => "Styles",
        EffectLibraryPage.EFFECTS => "Effects",
        EffectLibraryPage.VOICES => "Voices",
        _ => "Transfer"
    }));
    public string? InlineError => backgroundError ?? loadError ?? (CurrentPage switch
    {
        EffectLibraryPage.EXPORT_PRESETS => ExportPresets.Error,
        EffectLibraryPage.STYLES => Styles.Error,
        EffectLibraryPage.EFFECTS => Effects.Error,
        EffectLibraryPage.VOICES => Voices.MigrationError,
        _ => null
    });
    public bool HasInlineError => !string.IsNullOrWhiteSpace(InlineError);
    public string? Error => operationError ?? InlineError ?? (CurrentPage == EffectLibraryPage.VOICES ? Voices.Error : null);
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    internal Func<Guid>? GetRevision { get; set; }
    internal Func<LibraryListOrder, IReadOnlyList<Guid>, Task>? SaveOrderAsync { get; set; }
    internal Task OrderCompletion { get; private set; } = Task.CompletedTask;

    internal void Move(LibraryListOrder order, int boundary)
    {
        if (GetRevision?.Invoke() != order.Revision || !OrderCompletion.IsCompleted || SaveOrderAsync is null)
        {
            return;
        }
        var updated = LibraryListOrder.Insert(order.Ids, order.Selection, boundary);
        if (!order.Ids.SequenceEqual(updated))
        {
            OrderCompletion = SaveOrderAsync(order, updated);
        }
    }

    internal Task NavigationCompletion { get; private set; } = Task.CompletedTask;

    public EffectLibraryPage CurrentPage
    {
        get => (EffectLibraryPage)pageIndex;
        set => PageIndex = (int)value;
    }

    public int PageIndex
    {
        get => pageIndex;
        set
        {
            if (!navigating)
            {
                NavigationCompletion = SelectPageAsync((EffectLibraryPage)value);
            }
        }
    }

    /// <summary>Select the page after processing the drafts that have not been saved on the current page.</summary>
    public async Task<bool> SelectPageAsync(EffectLibraryPage page)
    {
        if (!Enum.IsDefined(page) || navigating)
        {
            OnPropertyChanged(nameof(CurrentPage));
            OnPropertyChanged(nameof(PageIndex));
            return false;
        }
        if (CurrentPage == page)
        {
            return true;
        }
        navigating = true;
        OnPropertyChanged(nameof(IsNavigationAvailable));
        try
        {
            if (CurrentPage == EffectLibraryPage.STYLES)
            {
                await Styles.SelectionCompletion;
                if (Styles.SaveDraftAsync is not null && !await Styles.PrepareToLeaveAsync())
                {
                    return false;
                }
            }
            else if (CurrentPage == EffectLibraryPage.EFFECTS)
            {
                await Effects.SelectionCompletion;
                if (Effects.SaveDraftAsync is not null && !await Effects.PrepareToLeaveAsync())
                {
                    return false;
                }
            }
            else if (CurrentPage == EffectLibraryPage.VOICES)
            {
                await Voices.SelectionCompletion;
                if (!await Voices.PrepareToLeaveAsync())
                {
                    return false;
                }
            }
            else if (CurrentPage == EffectLibraryPage.EXPORT_PRESETS)
            {
                await ExportPresets.SelectionCompletion;
                if (ExportPresets.SaveDraftAsync is not null && !await ExportPresets.PrepareToLeaveAsync())
                {
                    return false;
                }
            }
            pageIndex = (int)page;
            OnPropertyChanged(nameof(IsExportPresetsVisible));
            OnPropertyChanged(nameof(IsStylesVisible));
            OnPropertyChanged(nameof(IsEffectsVisible));
            OnPropertyChanged(nameof(IsTransferVisible));
            OnPropertyChanged(nameof(IsVoicesVisible));
            OnPropertyChanged(nameof(PageTitle));
            RefreshError();
            return true;
        }
        finally
        {
            navigating = false;
            OnPropertyChanged(nameof(IsNavigationAvailable));
            OnPropertyChanged(nameof(PageIndex));
            OnPropertyChanged(nameof(CurrentPage));
        }
    }

    internal void SetLoadError(string? message)
    {
        if (loadError != message)
        {
            loadError = message;
            RefreshError();
        }
    }

    internal void RecordOperationError(string? message)
    {
        if (operationError != message || message is null && backgroundError is not null)
        {
            if (message is null)
            {
                backgroundError = null;
            }
            operationError = message;
            RefreshError();
        }
    }

    internal void SetBackgroundError(string message)
    {
        if (backgroundError != message)
        {
            backgroundError = message;
            RefreshError();
        }
    }

    /// <summary>Refresh the language settings, while keeping the options for editing and importing intact.</summary>
    public void RefreshLanguage()
    {
        Styles.RefreshLanguage();
        Effects.RefreshLanguage();
        ExportPresets.RefreshLanguage();
        Transfer.RefreshLanguage();
        Voices.RefreshLanguage();
        SetProperty(ref title, Localization.Get("EffectLibrary.Title"), nameof(Title));
        OnPropertyChanged(nameof(SelectedScriptsLabel));
        OnPropertyChanged(nameof(SelectedPresetsLabel));
        OnPropertyChanged(nameof(PageTitle));
        RefreshError();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == Effects && e.PropertyName is nameof(Effects.SelectedEffect) or nameof(Effects.SelectedIds))
        {
            OnPropertyChanged(nameof(SelectedScriptsLabel));
        }
        if (sender == ExportPresets && e.PropertyName is nameof(ExportPresets.SelectedPreset) or nameof(ExportPresets.SelectedIds))
        {
            OnPropertyChanged(nameof(SelectedPresetsLabel));
        }
        if (e.PropertyName == nameof(Error))
        {
            operationError = null;
            backgroundError = null;
            RefreshError();
        }
    }

    private void RefreshError()
    {
        OnPropertyChanged(nameof(InlineError));
        OnPropertyChanged(nameof(HasInlineError));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }
}
