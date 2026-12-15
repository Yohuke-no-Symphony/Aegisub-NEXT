using System.ComponentModel;
using System.Globalization;
using AegiNext.Core.Projects;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Editing;

/// <summary>Maintaining the original draft's left and right margins and vertical spacing, without any interface or project-related considerations.</summary>
public sealed class SubtitleMarginsDraft : ObservableObject
{
    private const double MAX_MARGIN = 32768;
    private SubtitleMargins source = new();
    private CultureInfo leftCulture = CultureInfo.CurrentCulture;
    private CultureInfo rightCulture = CultureInfo.CurrentCulture;
    private CultureInfo verticalCulture = CultureInfo.CurrentCulture;
    private bool loading;

    /// <summary>Create three independent draft margins and load the default margins.</summary>
    public SubtitleMarginsDraft()
    {
        Left.PropertyChanged += FieldChanged;
        Right.PropertyChanged += FieldChanged;
        Vertical.PropertyChanged += FieldChanged;
        Load(new());
    }

    public NumericValueDraft Left { get; } = new() { PreserveDoublePrecision = true };
    public NumericValueDraft Right { get; } = new() { PreserveDoublePrecision = true };
    public NumericValueDraft Vertical { get; } = new() { PreserveDoublePrecision = true };
    public bool IsDirty => !TryRead(Left, leftCulture, out var left) || left != source.Left ||
                           !TryRead(Right, rightCulture, out var right) || right != source.Right ||
                           !TryRead(Vertical, verticalCulture, out var vertical) || vertical != source.Vertical;
    public SubtitleMargins? DiagramMargins => Validate() is null ? CreateMargins() : null;
    public event EventHandler? Changed;

    /// <summary>Load the verified margins, update the recovery snapshot without causing any user-edited events.</summary>
    public void Load(SubtitleMargins margins, CultureInfo? culture = null)
    {
        ValidateSource(margins.Left);
        ValidateSource(margins.Right);
        ValidateSource(margins.Vertical);
        loading = true;
        try
        {
            source = margins;
            leftCulture = rightCulture = verticalCulture = culture ?? CultureInfo.CurrentCulture;
            LoadValue(Left, margins.Left, leftCulture);
            LoadValue(Right, margins.Right, rightCulture);
            LoadValue(Vertical, margins.Vertical, verticalCulture);
        }
        finally
        {
            loading = false;
        }
        NotifyState();
    }

    /// <summary>Return the first invalid field. The original text can continue to be edited, without returning to the previous valid projection.</summary>
    public string? Validate()
    {
        if (!TryRead(Left, leftCulture, out _))
        {
            return "MarginLeftInput";
        }
        if (!TryRead(Right, rightCulture, out _))
        {
            return "MarginRightInput";
        }
        if (!TryRead(Vertical, verticalCulture, out _))
        {
            return "MarginVerticalInput";
        }
        return null;
    }

    /// <summary>Create three-axis margins based on the verified original text. Maintain the precision of double-precision values as well as the precision provided by the user.</summary>
    public SubtitleMargins CreateMargins()
    {
        if (!TryRead(Left, leftCulture, out var left) ||
            !TryRead(Right, rightCulture, out var right) ||
            !TryRead(Vertical, verticalCulture, out var vertical))
        {
            throw new InvalidDataException("The draft of the subtitle margin is invalid.");
        }
        return new(left, right, vertical);
    }

    /// <summary>Only the values of the specified fields that were last loaded are restored. The incomplete inputs for other fields remain unchanged.</summary>
    public bool RestoreField(string key)
    {
        return key switch
        {
            "MarginLeftInput" => LoadField(key, source.Left, leftCulture),
            "MarginRightInput" => LoadField(key, source.Right, rightCulture),
            "MarginVerticalInput" => LoadField(key, source.Vertical, verticalCulture),
            _ => false
        };
    }

    /// <summary>Replace a field and restore its snapshot, so that the host can restore the margin based on the currently committed subtitle.</summary>
    public bool LoadField(string key, double original, CultureInfo? culture = null)
    {
        var field = key switch
        {
            "MarginLeftInput" => Left,
            "MarginRightInput" => Right,
            "MarginVerticalInput" => Vertical,
            _ => null
        };
        if (field is null)
        {
            return false;
        }
        ValidateSource(original);
        var formatCulture = culture ?? CultureInfo.CurrentCulture;
        loading = true;
        try
        {
            switch (key)
            {
                case "MarginLeftInput":
                    source = source with { Left = original };
                    leftCulture = formatCulture;
                    break;
                case "MarginRightInput":
                    source = source with { Right = original };
                    rightCulture = formatCulture;
                    break;
                case "MarginVerticalInput":
                    source = source with { Vertical = original };
                    verticalCulture = formatCulture;
                    break;
            }
            LoadValue(field, original, formatCulture);
        }
        finally
        {
            loading = false;
        }
        RaiseChanged();
        return true;
    }

    private static void LoadValue(NumericValueDraft field, double original, CultureInfo culture)
    {
        field.Value = (decimal)original;
        field.RawText = original.ToString("R", culture);
    }

    private static bool TryRead(NumericValueDraft field, CultureInfo culture, out double value)
    {
        return double.TryParse(field.RawText, NumberStyles.Float, culture, out value) &&
               double.IsFinite(value) && value is >= 0 and <= MAX_MARGIN;
    }

    private static void ValidateSource(double value)
    {
        if (!double.IsFinite(value) || value is < 0 or > MAX_MARGIN)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    private void FieldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!loading && args.PropertyName == nameof(NumericValueDraft.RawText))
        {
            RaiseChanged();
        }
    }

    private void RaiseChanged()
    {
        NotifyState();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(DiagramMargins));
    }
}
