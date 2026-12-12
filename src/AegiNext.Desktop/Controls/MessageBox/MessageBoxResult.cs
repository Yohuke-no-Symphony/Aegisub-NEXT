namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>记录窗口结束时的操作。区分确认、取消、第三操作和窗口关闭。</summary>
public record MessageBoxResult(MessageBoxAction Action)
{
    public bool IsConfirmed => Action == MessageBoxAction.OK;
}
