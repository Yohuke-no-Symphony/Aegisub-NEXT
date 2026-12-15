using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Editing;

/// <summary>Retains the pure draft with incomplete numerical inputs, without holding any interface controls.</summary>
public sealed class NumericValueDraft : ObservableObject
{
    private string rawText = string.Empty;
    private decimal? value;

    /// <summary>When the decimal format cannot retain non-zero double-precision values, it will retain the values from the previous control projection and the original text.</summary>
    public bool PreserveDoublePrecision { get; init; }

    public string RawText
    {
        get => rawText;
        set
        {
            if (SetProperty(ref rawText, value))
            {
                if (Parse() is { } number)
                {
                    Value = number;
                }
                else if (rawText.Length == 0)
                {
                    Value = null;
                }
            }
        }
    }

    /// <summary>The final valid value of the control element is displayed; any invalid original text remains as it was before projection. Explicitly empty text will have no value displayed at all.</summary>
    public decimal? Value
    {
        get => value;
        set
        {
            if (value is not null || rawText.Length == 0)
            {
                SetProperty(ref this.value, value);
            }
        }
    }

    /// <summary>The original text is read based on the current interface language. Any invalid content will remain unchanged.</summary>
    public decimal? Parse()
    {
        if (!decimal.TryParse(rawText, NumberStyles.Float, CultureInfo.CurrentCulture, out var number))
        {
            return null;
        }
        if (PreserveDoublePrecision && number == 0 &&
            double.TryParse(rawText, NumberStyles.Float, CultureInfo.CurrentCulture, out var doubleValue) && doubleValue != 0)
        {
            return null;
        }
        return number;
    }

    /// <summary>Load the values from the verified model, explicitly replacing the previous draft.</summary>
    public void Load(double number)
    {
        if (PreserveDoublePrecision)
        {
            RawText = number.ToString("R", CultureInfo.CurrentCulture);
            return;
        }
        var loaded = (decimal)number;
        Value = loaded;
        RawText = loaded.ToString(CultureInfo.CurrentCulture);
    }
}
