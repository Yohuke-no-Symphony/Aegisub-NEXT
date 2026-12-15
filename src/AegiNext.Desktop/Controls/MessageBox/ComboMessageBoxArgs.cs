namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Specify the options for dropdown selection, the displayed text, and the initial option.</summary>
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
