namespace AegiNext.Desktop.Controls.MessageBox;

internal sealed class ComboMessageBoxViewModel(MessageBoxInputArgs args, IReadOnlyList<string> items, int defaultIndex)
    : MessageBoxInputViewModel(args)
{
    private int selectedIndex = defaultIndex;

    public IReadOnlyList<string> Items { get; } = items;

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            if (SetProperty(ref selectedIndex, value))
            {
                ChooseActionCommand.NotifyCanExecuteChanged();
            }
        }
    }

    protected override bool CanConfirm => SelectedIndex >= 0 && SelectedIndex < Items.Count;

    protected override MessageBoxResult CreateResult(MessageBoxAction action) =>
        action == MessageBoxAction.OK
            ? new ComboMessageBoxResult<int>(action, SelectedIndex, SelectedIndex)
            : new ComboMessageBoxResult<int>(action, default, -1);
}
