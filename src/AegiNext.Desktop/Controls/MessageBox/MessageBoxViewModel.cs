using AegiNext.Desktop.I18n;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;

namespace AegiNext.Desktop.Controls.MessageBox;

internal abstract class MessageBoxViewModel : ObservableObject, IDisposable
{
    private readonly MessageBoxArgs args;
    private bool disposed;

    protected MessageBoxViewModel(MessageBoxArgs args)
    {
        this.args = args;
        ChooseActionCommand = new(ChooseAction, CanChooseAction);
    }

    internal event Action<MessageBoxResult>? Completed;

    public RelayCommand<MessageBoxAction> ChooseActionCommand { get; }
    public string Title => Resolve(args.Title, args.TitleProvider);
    public string Message => Resolve(args.Message, args.MessageProvider);
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public string OkButtonText => Resolve(args.OkButtonText, args.OkButtonTextProvider, "Workbench.Confirm");
    public string CancelButtonText => Resolve(args.CancelButtonText, args.CancelButtonTextProvider, "Workbench.Cancel");
    public virtual string ThirdButtonText => string.Empty;
    public virtual bool ShowCancel => false;
    public virtual bool ShowThird => false;
    public virtual MessageBoxAction DefaultAction => MessageBoxAction.OK;
    public virtual Geometry? IconGeometry => null;
    public virtual MaterialIconKind IconKind => MaterialIconKind.InformationOutline;
    public virtual bool HasStandardIcon => false;
    public bool HasCustomIcon => IconGeometry is not null;
    public bool HasIcon => HasStandardIcon || HasCustomIcon;
    public virtual string Detail => string.Empty;
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
    public virtual string Footer => string.Empty;
    public bool HasFooter => !string.IsNullOrEmpty(Footer);
    public virtual string? Error => null;
    public bool HasError => Error is not null;
    public bool IsOkDefault => DefaultAction == MessageBoxAction.OK;
    public bool IsCancelDefault => DefaultAction == MessageBoxAction.CANCEL;
    public bool IsThirdDefault => DefaultAction == MessageBoxAction.THIRD;
    protected virtual bool CanConfirm => true;

    internal void ObserveLanguage()
    {
        Localization.LanguageChanged += OnLanguageChanged;
    }

    protected static string Resolve(string text, Func<string>? provider, string? fallbackKey = null)
    {
        var value = provider?.Invoke() ?? text;
        return value.Length == 0 && fallbackKey is not null ? Localization.Get(fallbackKey) : value;
    }

    protected abstract MessageBoxResult CreateResult(MessageBoxAction action);

    protected void RefreshValidation()
    {
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        ChooseActionCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Localization.LanguageChanged -= OnLanguageChanged;
        ChooseActionCommand.NotifyCanExecuteChanged();
    }

    private bool CanChooseAction(MessageBoxAction action)
    {
        return !disposed && (action switch
        {
            MessageBoxAction.OK => CanConfirm,
            MessageBoxAction.CANCEL => true,
            MessageBoxAction.THIRD => ShowThird,
            _ => false
        });
    }

    private void ChooseAction(MessageBoxAction action)
    {
        if (CanChooseAction(action))
        {
            Completed?.Invoke(CreateResult(action));
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(string.Empty);
    }
}
