namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>确认下拉选项时返回原始选项及索引。取消时索引为负一。</summary>
public sealed record ComboMessageBoxResult<TComboItem>(MessageBoxAction Action, TComboItem? SelectedItem, int SelectedIndex)
    : MessageBoxResult(Action);
