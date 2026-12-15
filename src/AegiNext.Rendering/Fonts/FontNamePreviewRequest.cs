using AegiNext.Core.Projects;

namespace AegiNext.Rendering.Fonts;

/// <summary>The complete font identity for the font menu name, along with the DIP layout parameters. The render scaling converts DIP to physical pixels.</summary>
public readonly record struct FontNamePreviewRequest(
    string FamilyName,
    SubtitleFontVariant? Variant,
    string Text,
    double FontSize,
    double RenderScale,
    double MaxWidth)
{
    private const int MAXIMUM_NAME_LENGTH = 512;

    internal void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(FamilyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(Text);
        if (FamilyName.Length > MAXIMUM_NAME_LENGTH || Text.Length > MAXIMUM_NAME_LENGTH)
        {
            throw new ArgumentException("The preview name must be within the font catalog's allowed length range.");
        }

        ValidatePositiveFinite(FontSize, nameof(FontSize));
        ValidatePositiveFinite(RenderScale, nameof(RenderScale));
        ValidatePositiveFinite(MaxWidth, nameof(MaxWidth));
    }

    private static void ValidatePositiveFinite(double value, string parameter)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(parameter, value, "The preview size and render scale must be finite and positive.");
        }
    }
}
