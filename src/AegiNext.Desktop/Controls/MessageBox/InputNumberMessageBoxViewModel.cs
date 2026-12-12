using System.Globalization;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.Input;

namespace AegiNext.Desktop.Controls.MessageBox;

internal sealed class InputNumberMessageBoxViewModel : MessageBoxInputViewModel
{
    private readonly InputNumberMessageBoxArgs args;
    private string rawText;

    public InputNumberMessageBoxViewModel(InputNumberMessageBoxArgs args) : base(args)
    {
        this.args = args;
        Minimum = args.Minimum ?? (args.IsInt ? int.MinValue : double.MinValue);
        Maximum = args.Maximum ?? (args.IsInt ? int.MaxValue : double.MaxValue);
        if (!double.IsFinite(Minimum) || !double.IsFinite(Maximum) || Minimum > Maximum ||
            (args.IsInt && (Minimum < int.MinValue || Maximum > int.MaxValue ||
                Math.Ceiling(Minimum) > Math.Floor(Maximum))))
        {
            throw new ArgumentOutOfRangeException(nameof(args), "The numeric bounds must define a valid range.");
        }

        if (args.IsInt)
        {
            Minimum = Math.Ceiling(Minimum);
            Maximum = Math.Floor(Maximum);
        }

        rawText = args.Value.ToString(CultureInfo.CurrentCulture);
        if (!TryGetValue(out _))
        {
            throw new ArgumentOutOfRangeException(nameof(args), "The initial value must be within the numeric range.");
        }

        IncreaseCommand = new(() => Step(1), () => TryGetValue(out var value) && value < Maximum);
        DecreaseCommand = new(() => Step(-1), () => TryGetValue(out var value) && value > Minimum);
    }

    public double Minimum { get; }
    public double Maximum { get; }
    public decimal InputMinimum => ProjectToDecimal(Minimum);
    public decimal InputMaximum => ProjectToDecimal(Maximum);
    public bool EnableLabelDrag => args.EnableLabelDrag;
    public bool ShowPlainLabel => HasLabel && !EnableLabelDrag;
    public bool ShowDragLabel => HasLabel && EnableLabelDrag;
    public bool ShowUpDown => args.ShowUpDown;
    public RelayCommand IncreaseCommand { get; }
    public RelayCommand DecreaseCommand { get; }
    public override string? Error
    {
        get
        {
            if (CanConfirm)
            {
                return null;
            }

            if (args.IsInt)
            {
                return Localization.Format("Workbench.IntegerInputInvalid", Minimum, Maximum);
            }

            return args.Minimum.HasValue && args.Maximum.HasValue
                ? Localization.Format("Workbench.NumberInputInvalid", Minimum, Maximum)
                : Localization.Get("Workbench.InvalidValue");
        }
    }

    public string RawText
    {
        get => rawText;
        set
        {
            if (SetProperty(ref rawText, value ?? string.Empty))
            {
                RefreshValidation();
                IncreaseCommand.NotifyCanExecuteChanged();
                DecreaseCommand.NotifyCanExecuteChanged();
            }
        }
    }

    protected override bool CanConfirm => TryGetValue(out _);

    protected override MessageBoxResult CreateResult(MessageBoxAction action) =>
        new InputNumberMessageBoxResult(action, action == MessageBoxAction.OK && TryGetValue(out var value) ? value : null);

    private bool TryGetValue(out double value)
    {
        if (args.IsInt)
        {
            var parsed = int.TryParse(RawText, NumberStyles.Integer, CultureInfo.CurrentCulture, out var integer);
            value = integer;
            return parsed && value >= Minimum && value <= Maximum;
        }

        return double.TryParse(RawText, NumberStyles.Float, CultureInfo.CurrentCulture, out value) &&
            double.IsFinite(value) && value >= Minimum && value <= Maximum;
    }

    private void Step(int direction)
    {
        if (TryGetValue(out var value))
        {
            RawText = Math.Clamp(value + direction, Minimum, Maximum).ToString(CultureInfo.CurrentCulture);
        }
    }

    private static decimal ProjectToDecimal(double value)
    {
        if (value <= (double)decimal.MinValue)
        {
            return decimal.MinValue;
        }

        return value >= (double)decimal.MaxValue ? decimal.MaxValue : (decimal)value;
    }
}
