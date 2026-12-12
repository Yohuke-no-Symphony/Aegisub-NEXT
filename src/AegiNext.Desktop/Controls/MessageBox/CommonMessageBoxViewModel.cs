using Avalonia.Media;
using Material.Icons;

namespace AegiNext.Desktop.Controls.MessageBox;

internal sealed class CommonMessageBoxViewModel(CommonMessageBoxArgs args) : MessageBoxViewModel(args)
{
    public override bool ShowCancel => args.ShowCancel;
    public override bool ShowThird => args.ShowThird;
    public override string ThirdButtonText => Resolve(args.ThirdButtonText, args.ThirdButtonTextProvider, "Workbench.No");
    public override string Detail => Resolve(args.Detail, args.DetailProvider);
    public override string Footer => Resolve(args.Footer, args.FooterProvider);
    public override MessageBoxAction DefaultAction => args.DefaultAction switch
    {
        MessageBoxAction.CANCEL when ShowCancel => MessageBoxAction.CANCEL,
        MessageBoxAction.THIRD when ShowThird => MessageBoxAction.THIRD,
        _ => MessageBoxAction.OK
    };
    public override Geometry? IconGeometry => args.Icon?.Data;
    public override bool HasStandardIcon => !HasCustomIcon && args.IconKind != MessageBoxIcon.NONE;
    public override MaterialIconKind IconKind => args.IconKind switch
    {
        MessageBoxIcon.WARN => MaterialIconKind.AlertOutline,
        MessageBoxIcon.ERROR => MaterialIconKind.AlertCircleOutline,
        MessageBoxIcon.QUESTION => MaterialIconKind.HelpCircleOutline,
        _ => MaterialIconKind.InformationOutline
    };

    protected override MessageBoxResult CreateResult(MessageBoxAction action) => new CommonMessageBoxResult(action);
}
