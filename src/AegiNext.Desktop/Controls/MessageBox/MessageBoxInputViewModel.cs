namespace AegiNext.Desktop.Controls.MessageBox;

internal abstract class MessageBoxInputViewModel(MessageBoxInputArgs args) : MessageBoxViewModel(args)
{
    public string Label => Resolve(args.Label, args.LabelProvider);
    public bool HasLabel => !string.IsNullOrEmpty(Label);
    public string Hint => Resolve(args.Hint, args.HintProvider);
    public bool HasHint => !string.IsNullOrEmpty(Hint);
    public override bool ShowCancel => args.ShowCancel;
}
