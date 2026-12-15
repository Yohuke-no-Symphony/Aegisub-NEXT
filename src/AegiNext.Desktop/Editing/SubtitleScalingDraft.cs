using System.ComponentModel;
using System.Globalization;
using AegiNext.Core.Projects;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Editing;

/// <summary>Retain the original dimensions and draft with proper aspect ratio. This draft does not contain any interface controls or project-related details.</summary>
public sealed class SubtitleScalingDraft : ObservableObject
{
    private const int MAX_REFERENCE_DIMENSION = 32768;
    private SubtitleScalingSettings source = new();
    private CultureInfo widthCulture = CultureInfo.CurrentCulture;
    private CultureInfo heightCulture = CultureInfo.CurrentCulture;
    private double matchWidthOrHeight = 0.5;
    private bool loading;

    /// <summary>Create two independent draft values and load them in 1920×1080 resolution with a balanced width-to-height ratio.</summary>
    public SubtitleScalingDraft()
    {
        ReferenceWidth.PropertyChanged += FieldChanged;
        ReferenceHeight.PropertyChanged += FieldChanged;
        Load(new());
    }

    public NumericValueDraft ReferenceWidth { get; } = new();
    public NumericValueDraft ReferenceHeight { get; } = new();
    public event EventHandler? Changed;

    /// <summary>Zero is used for width, one for height. The intermediate values are mixed using logarithms. Invalid drafts are reported through the verification process.</summary>
    public double MatchWidthOrHeight
    {
        get => matchWidthOrHeight;
        set
        {
            if (SetProperty(ref matchWidthOrHeight, value) && !loading)
            {
                RaiseChanged();
            }
        }
    }

    public bool IsDirty => !TryReadDimension(ReferenceWidth, widthCulture, out var width) || width != source.ReferenceWidth ||
                           !TryReadDimension(ReferenceHeight, heightCulture, out var height) || height != source.ReferenceHeight ||
                           !MatchWidthOrHeight.Equals(source.MatchWidthOrHeight);

    /// <summary>Loaded the committed settings, updated the recovery snapshot without generating any user modification events.</summary>
    public void Load(SubtitleScalingSettings settings, CultureInfo? culture = null)
    {
        ProjectValidator.ValidateSubtitleScaling(settings);
        loading = true;
        try
        {
            source = settings;
            widthCulture = heightCulture = culture ?? CultureInfo.CurrentCulture;
            LoadDimension(ReferenceWidth, settings.ReferenceWidth, widthCulture);
            LoadDimension(ReferenceHeight, settings.ReferenceHeight, heightCulture);
            MatchWidthOrHeight = settings.MatchWidthOrHeight;
        }
        finally
        {
            loading = false;
        }
        OnPropertyChanged(nameof(IsDirty));
    }

    /// <summary>Returns the first invalid field. The reference width and height must be integers from 1 to 32,768.</summary>
    public string? Validate()
    {
        if (!TryReadDimension(ReferenceWidth, widthCulture, out _))
        {
            return "ReferenceWidthInput";
        }
        if (!TryReadDimension(ReferenceHeight, heightCulture, out _))
        {
            return "ReferenceHeightInput";
        }
        return double.IsFinite(MatchWidthOrHeight) && MatchWidthOrHeight is >= 0 and <= 1
            ? null : "MatchWidthOrHeightInput";
    }

    /// <summary>Read the verified original data, and create persistent reference dimensions and matching settings.</summary>
    public SubtitleScalingSettings CreateSettings()
    {
        if (Validate() is not null)
        {
            throw new InvalidDataException("The draft subtitle reference dimensions are invalid.");
        }
        _ = TryReadDimension(ReferenceWidth, widthCulture, out var width);
        _ = TryReadDimension(ReferenceHeight, heightCulture, out var height);
        return new()
        {
            ReferenceWidth = width, ReferenceHeight = height, MatchWidthOrHeight = MatchWidthOrHeight
        };
    }

    /// <summary>Only the values of the specified fields from the most recent load are restored. All other fields remain unprocessed.</summary>
    public bool RestoreField(string fieldKey)
    {
        return fieldKey switch
        {
            "ReferenceWidthInput" => LoadField(fieldKey, source.ReferenceWidth, widthCulture),
            "ReferenceHeightInput" => LoadField(fieldKey, source.ReferenceHeight, heightCulture),
            "MatchWidthOrHeightInput" => LoadField(fieldKey, source.MatchWidthOrHeight),
            _ => false
        };
    }

    /// <summary>Replace individual fields and restore snapshots, allowing the host to recover the input based on the currently committed subtitle.</summary>
    public bool LoadField(string fieldKey, double number, CultureInfo? culture = null)
    {
        var settings = fieldKey switch
        {
            "ReferenceWidthInput" when double.IsFinite(number) && number.Equals(Math.Truncate(number)) && number is >= 1 and <= MAX_REFERENCE_DIMENSION
                => source with { ReferenceWidth = (int)number },
            "ReferenceHeightInput" when double.IsFinite(number) && number.Equals(Math.Truncate(number)) && number is >= 1 and <= MAX_REFERENCE_DIMENSION
                => source with { ReferenceHeight = (int)number },
            "MatchWidthOrHeightInput" when double.IsFinite(number) && number is >= 0 and <= 1
                => source with { MatchWidthOrHeight = number },
            "ReferenceWidthInput" or "ReferenceHeightInput" or "MatchWidthOrHeightInput"
                => throw new ArgumentOutOfRangeException(nameof(number)),
            _ => null
        };
        if (settings is null)
        {
            return false;
        }
        source = settings;
        loading = true;
        try
        {
            switch (fieldKey)
            {
                case "ReferenceWidthInput":
                    widthCulture = culture ?? CultureInfo.CurrentCulture;
                    LoadDimension(ReferenceWidth, settings.ReferenceWidth, widthCulture);
                    break;
                case "ReferenceHeightInput":
                    heightCulture = culture ?? CultureInfo.CurrentCulture;
                    LoadDimension(ReferenceHeight, settings.ReferenceHeight, heightCulture);
                    break;
                case "MatchWidthOrHeightInput":
                    MatchWidthOrHeight = settings.MatchWidthOrHeight;
                    break;
            }
        }
        finally
        {
            loading = false;
        }
        RaiseChanged();
        return true;
    }

    private static void LoadDimension(NumericValueDraft field, int number, CultureInfo culture)
    {
        field.Value = number;
        field.RawText = number.ToString(culture);
    }

    private static bool TryReadDimension(NumericValueDraft field, CultureInfo culture, out int number)
    {
        number = 0;
        if (!decimal.TryParse(field.RawText, NumberStyles.Float, culture, out var parsed) ||
            parsed != decimal.Truncate(parsed) || parsed is < 1 or > MAX_REFERENCE_DIMENSION)
        {
            return false;
        }
        number = (int)parsed;
        return true;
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
        OnPropertyChanged(nameof(IsDirty));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
