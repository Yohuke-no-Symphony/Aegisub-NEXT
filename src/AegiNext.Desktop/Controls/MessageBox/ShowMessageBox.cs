using AegiNext.Desktop.I18n;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>在指定所有者上打开工作台模态对话框并返回用户操作。</summary>
public static class ShowMessageBox
{
    /// <summary>打开单按钮或多按钮的提示窗口。</summary>
    public static Task<CommonMessageBoxResult> Common(CommonMessageBoxArgs args)
    {
        return Show(args, () => new CommonMessageBox(args), static action => new CommonMessageBoxResult(action));
    }

    /// <summary>以默认图标与按钮标签显示提示或确认窗口。</summary>
    public static Task<CommonMessageBoxResult> Common(Window owner, string title, string message, bool showCancel = false)
    {
        return Common(new() { Owner = owner, Title = title, Message = message, ShowCancel = showCancel });
    }

    /// <summary>打开下拉选择窗口，并返回所选原始对象。</summary>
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

    /// <summary>打开下拉选择窗口。</summary>
    public static Task<ComboMessageBoxResult<TComboItem>> Combo<TComboItem>(Window owner, string title, string message,
        IEnumerable<TComboItem> items, int defaultIndex = -1)
    {
        return Combo(new ComboMessageBoxArgs<TComboItem>
        {
            Owner = owner, Title = title, Message = message, ComboItems = items.ToList(), DefaultIndex = defaultIndex
        });
    }

    /// <summary>打开颜色对话框，等待已启动的存色操作完成后返回用户选择。</summary>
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

    /// <summary>打开整数或小数输入窗口。</summary>
    public static Task<InputNumberMessageBoxResult> InputNumber(InputNumberMessageBoxArgs args)
    {
        return Show(args, () => new InputNumberMessageBox(args), static action => new InputNumberMessageBoxResult(action, null));
    }

    /// <summary>以初始值打开数值输入窗口。</summary>
    public static Task<InputNumberMessageBoxResult> InputNumber(Window owner, string title, string message, double value = 0,
        bool isInt = false)
    {
        return InputNumber(new InputNumberMessageBoxArgs
        {
            Owner = owner, Title = title, Message = message, Value = value, IsInt = isInt
        });
    }

    /// <summary>打开单行、多行或代码输入窗口。</summary>
    public static Task<InputStringMessageBoxResult> InputString(InputStringMessageBoxArgs args)
    {
        return Show(args, () => new InputStringMessageBox(args), static action => new InputStringMessageBoxResult(action, null));
    }

    /// <summary>以初始文字打开单行输入窗口。</summary>
    public static Task<InputStringMessageBoxResult> InputString(Window owner, string title, string message, string value = "")
    {
        return InputString(new InputStringMessageBoxArgs { Owner = owner, Title = title, Message = message, Value = value });
    }

    /// <summary>显示单确认按钮的信息。</summary>
    public static Task Info(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        return ShowNotice(owner, title, message, MessageBoxIcon.INFO, cancellationToken);
    }

    /// <summary>显示单确认按钮的警告。</summary>
    public static Task Warn(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        return ShowNotice(owner, title, message, MessageBoxIcon.WARN, cancellationToken);
    }

    /// <summary>显示单确认按钮的错误。</summary>
    public static Task Error(Window owner, string title, string message, CancellationToken cancellationToken = default)
    {
        return ShowNotice(owner, title, message, MessageBoxIcon.ERROR, cancellationToken);
    }

    /// <summary>显示是与否两个按钮。按下是返回 true。</summary>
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
