using AegiNext.Desktop.I18n;
using Avalonia.Media;

namespace AegiNext.Desktop.Controls.MessageBox;

internal sealed class InputStringMessageBoxViewModel : MessageBoxInputViewModel
{
    private readonly InputStringMessageBoxArgs args;
    private string value;

    public InputStringMessageBoxViewModel(InputStringMessageBoxArgs args) : base(args)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(args.MaxLength ?? 1);
        this.args = args;
        value = args.Value;
    }

    public bool AcceptsReturn => args.UseTextArea || args.UseCodeEditor;
    public bool UseCodeEditor => args.UseCodeEditor;
    public bool SelectInitialValue => args.SelectInitialValue;
    public int MaxLength => args.MaxLength ?? int.MaxValue;
    public TextWrapping TextWrapping => AcceptsReturn && !UseCodeEditor ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public double MinInputHeight => AcceptsReturn ? 112 : 32;
    public override string? Error => CanConfirm ? null : Localization.Get(args.ValidationErrorKey);

    public string Value
    {
        get => value;
        set
        {
            if (SetProperty(ref this.value, value ?? string.Empty))
            {
                RefreshValidation();
            }
        }
    }

    protected override bool CanConfirm
    {
        get
        {
            var candidate = ResultValue;
            return candidate.Length <= MaxLength &&
                (!args.RejectBlank || !string.IsNullOrWhiteSpace(candidate)) &&
                (!args.RejectControlCharacters || !candidate.Any(char.IsControl)) &&
                (args.OnValidation?.Invoke(candidate) ?? true);
        }
    }

    private string ResultValue => args.Trim ? Value.Trim() : Value;

    protected override MessageBoxResult CreateResult(MessageBoxAction action) =>
        new InputStringMessageBoxResult(action, action == MessageBoxAction.OK ? ResultValue : null);
}
