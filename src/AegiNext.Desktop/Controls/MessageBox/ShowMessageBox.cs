using AegiNext.Desktop.I18n;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Open the workbench modal dialog box on the specified owner and return to the user's operations.</summary>
public static class ShowMessageBox
{
    /// <summary>Open the dialog window with a single button or multiple buttons.</summary>
    public static Task<CommonMessageBoxResult> Common(CommonMessageBoxArgs args)
    {
        return Show(args, () => new CommonMessageBox(args), static action => new CommonMessageBoxResult(action));
    }

    /// <summary>Use the default icons and button labels to display prompts or confirmation windows.</summary>
    public static Task<CommonMessageBoxResult> Common(Window owner, string title, string message, bool showCancel = false)
    {
        return Common(new() { Owner = owner, Title = title, Message = message, ShowCancel = showCancel });
    }

    /// <summary>Open the drop-down selection window, and return to the selected original object.</summary>
    public static async Task<ComboMessageBoxResult<TComboItem>> Combo<TComboItem>(ComboMessageBoxArgs<TComboItem> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        args.CancellationToken.ThrowIfCancellationRequested();
        var items = args.ComboItems.ToArray();
        var defaultIndex = args.DefaultIndex ??
            (args.HasDefaultItem ? Array.FindIndex(items, item => EqualityComparer<TComboItem>.Default.Equals(item, args.DefaultItem)) : -1);
        if (defaultIndex < -1 || defaultIndex >= items.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(args), "The default option index is outside the choice list.");
        }

        var result = await Show(args, () => new ComboMessageBox(args, new ComboMessageBoxViewModel(args,
            items.Select(item => args.ItemText?.Invoke(item) ?? Convert.ToString(item) ?? string.Empty).ToArray(),
            defaultIndex)), static action => new ComboMessageBoxResult<int>(action, default, -1));

        return new(result.Action, result.IsConfirmed ? items[result.SelectedIndex] : default, result.SelectedIndex);
    }

    /// <summary>Open the drop-down selection window.</summary>
    public static Task<ComboMessageBoxResult<TComboItem>> Combo<TComboItem>(Window owner, string title, string message,
        IEnumerable<TComboItem> items, int defaultIndex = -1)
    {
        return Combo(new ComboMessageBoxArgs<TComboItem>
        {
            Owner = owner, Title = title, Message = message, ComboItems = items.ToList(), DefaultIndex = defaultIndex
        });
    }

    /// <summary>Open the color dialog box. Wait for the ongoing color saving process to complete, then return to the user's selection interface.</summary>
    public static async Task<InputColorMessageBoxResult> InputColor(InputColorMessageBoxArgs args)
    {
        ArgumentNullException.ThrowIfNull(args);
        args.CancellationToken.ThrowIfCancellationRequested();
        var model = new InputColorMessageBoxViewModel(args);
        try
        {
            return await Show(args, () => new InputColorMessageBox(args, model),
                static action => new InputColorMessageBoxResult(action, null));
        }
        finally
        {
            await model.PendingChanges;
        }
    }

    /// <summary>Open the window for entering integers or decimals.</summary>
    public static Task<InputNumberMessageBoxResult> InputNumber(InputNumberMessageBoxArgs args)
    {
        return Show(args, () => new InputNumberMessageBox(args), static action => new InputNumberMessageBoxResult(action, null));
    }

    /// <summary>Open the numerical input window with default values.</summary>
    public static Task<InputNumberMessageBoxResult> InputNumber(Window owner, string title, string message, double value = 0,
        bool isInt = false)
    {
        return InputNumber(new InputNumberMessageBoxArgs
        {
            Owner = owner, Title = title, Message = message, Value = value, IsInt = isInt
        });
    }

    /// <summary>Open a single-line, multi-line, or code input window.</summary>
    public static Task<InputStringMessageBoxResult> InputString(InputStringMessageBoxArgs args)
    {
        return Show(args, () => new InputStringMessageBox(args), static action => new InputStringMessageBoxResult(action, null));
    }

    /// <summary>Open a single-line input window using the initial text.</summary>
    public static Task<InputStringMessageBoxResult> InputString(Window owner, string title, string message, string value = "")
    {
        return InputString(new InputStringMessageBoxArgs { Owner = owner, Title = title, Message = message, Value = value });
    }

    /// <summary>Displays information related to the single confirmation button.</summary>
    public static Task Info(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        return ShowNotice(owner, title, message, MessageBoxIcon.INFO, cancellationToken);
    }

    /// <summary>Display a warning indicating that the single confirmation button is active.</summary>
    public static Task Warn(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        return ShowNotice(owner, title, message, MessageBoxIcon.WARN, cancellationToken);
    }

    /// <summary>An error occurs when attempting to click the single confirmation button.</summary>
    public static Task Error(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        return ShowNotice(owner, title, message, MessageBoxIcon.ERROR, cancellationToken);
    }

    /// <summary>There are two buttons: "Yes" and "No". When the "Yes" button is pressed, the value returns to true.</summary>
    public static async Task<bool> Question(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        var result = await Common(new()
        {
            Owner = owner, Title = title, Message = message, IconKind = MessageBoxIcon.QUESTION, ShowCancel = true,
            OkButtonTextProvider = () => Localization.Get("Workbench.Yes"),
            CancelButtonTextProvider = () => Localization.Get("Workbench.No"),
            DefaultAction = MessageBoxAction.CANCEL, CancellationToken = cancellationToken
        });
        return result.IsConfirmed;
    }

    private static Task ShowNotice(Window owner, string title, string message, MessageBoxIcon icon,
        CancellationToken cancellationToken)
    {
        return Common(new()
        {
            Owner = owner, Title = title, Message = message, IconKind = icon, CancellationToken = cancellationToken
        });
    }

    private static async Task<TResult> Show<TResult>(MessageBoxArgs args, Func<MessageBoxWindow> create, Func<MessageBoxAction, TResult> fallback)
        where TResult : MessageBoxResult
    {
        ArgumentNullException.ThrowIfNull(args);
        args.CancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(args.Owner);
        Dispatcher.UIThread.VerifyAccess();
        var window = create();
        try
        {
            args.RegisterWindow?.Invoke(window);
            args.CancellationToken.ThrowIfCancellationRequested();
            var answer = window.ShowDialog<TResult?>(args.Owner);
            using var registration = args.CancellationToken.Register(
                () => Dispatcher.UIThread.Post(() => window.CloseIfOpen(fallback(MessageBoxAction.CANCEL))));
            return await answer ?? fallback(MessageBoxAction.CLOSED);
        }
        finally
        {
            window.CloseIfOpen();
        }
    }
}
