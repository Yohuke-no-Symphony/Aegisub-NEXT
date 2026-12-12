namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>指定下拉选择的选项、显示文本及初始选项。</summary>
public record ComboMessageBoxArgs<TComboItem> : MessageBoxInputArgs
{
    private TComboItem? defaultItem;

    public List<TComboItem> ComboItems { get; init; } = new();
    public TComboItem? DefaultItem
    {
        get => defaultItem;
        init
        {
            defaultItem = value;
            HasDefaultItem = true;
        }
    }
    public int? DefaultIndex { get; init; }
    public Func<TComboItem, string>? ItemText { get; init; }
    internal bool HasDefaultItem { get; private init; }
}
