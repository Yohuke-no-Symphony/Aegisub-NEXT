namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>When the dropdown options are confirmed, the original options and indices will be returned. If the operation is canceled, the index will be set to -1.</summary>
public sealed record ComboMessageBoxResult<TComboItem>(MessageBoxAction Action, TComboItem? SelectedItem, int SelectedIndex)
    : MessageBoxResult(Action);
