using System.ComponentModel;
using AegiNext.Desktop.EffectLibrary.Effects;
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
        Transfer.PropertyChanged += OnPageChanged;
        Voices.PropertyChanged += OnPageChanged;
    }

    public StyleLibraryViewModel Styles { get; } = new();
    public EffectScriptLibraryViewModel Effects { get; } = new();
    public EffectLibraryTransferViewModel Transfer { get; } = new();
    public VoiceLibraryViewModel Voices { get; } = new();
    public string Title => title;
    public bool IsNavigationAvailable => !navigating;
    public bool HasUnsavedTemplates => Styles.IsDirty || Effects.IsDirty;
    public bool IsStylesVisible => CurrentPage == EffectLibraryPage.STYLES;
    public bool IsEffectsVisible => CurrentPage == EffectLibraryPage.EFFECTS;
    public bool IsTransferVisible => CurrentPage == EffectLibraryPage.TRANSFER;
    public bool IsVoicesVisible => CurrentPage == EffectLibraryPage.VOICES;
    public string PageTitle => Localization.Get("EffectLibrary." + (CurrentPage switch
    {
        EffectLibraryPage.STYLES => "Styles",
        EffectLibraryPage.EFFECTS => "Effects",
        EffectLibraryPage.VOICES => "Voices",
        _ => "Transfer"
    }));
    public string? InlineError => backgroundError ?? loadError ?? (CurrentPage switch
    {
        EffectLibraryPage.STYLES => Styles.Error,
        EffectLibraryPage.EFFECTS => Effects.Error,
        EffectLibraryPage.VOICES => Voices.MigrationError,
        _ => null
    });
    public bool HasInlineError => !string.IsNullOrWhiteSpace(InlineError);
    public string? Error => operationError ?? InlineError ?? (CurrentPage == EffectLibraryPage.VOICES ? Voices.Error : null);
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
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
            pageIndex = (int)page;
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
        Transfer.RefreshLanguage();
        Voices.RefreshLanguage();
        SetProperty(ref title, Localization.Get("EffectLibrary.Title"), nameof(Title));
        OnPropertyChanged(nameof(PageTitle));
        RefreshError();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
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
