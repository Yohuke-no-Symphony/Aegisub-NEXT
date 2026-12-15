namespace AegiNext.Core.Projects;

/// <summary>The stable identity of the subtitle speaker and the display information stored independently within the project.</summary>
public sealed record ProjectSpeaker
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = string.Empty;
    public string Color { get; init; } = "#648ACB";

    /// <summary>Validate the speaker's identity, the names that can be displayed on the track, and the opaque sRGB color value.</summary>
    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 128 || Name.Any(char.IsControl) ||
            Color is not { Length: 7 } || Color[0] != '#' || !Color.Skip(1).All(char.IsAsciiHexDigit))
        {
            throw new InvalidDataException("The speaker ID, name, or color is invalid.");
        }
        ProjectValidator.ValidateText(Name);
    }
}
