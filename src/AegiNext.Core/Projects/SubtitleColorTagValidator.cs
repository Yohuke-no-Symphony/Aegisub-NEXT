using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Core.Projects;

/// <summary>The boundary validation for subtitle classification markers shared by personal libraries and projects.</summary>
public static class SubtitleColorTagValidator
{
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Project constants use ALL_UPPER.")]
    public const int MAXIMUM_TAGS = 10000;
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Project constants use ALL_UPPER.")]
    public const int MAXIMUM_NAME_LENGTH = 128;

    /// <summary>Verify that the identity is non-empty, the name is short, and the color value is a valid six-digit number as defined in HEX. No modifications to the definition are allowed.</summary>
    public static void Validate(SubtitleColorTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.Id == Guid.Empty || string.IsNullOrWhiteSpace(tag.Name) || tag.Name.Length > MAXIMUM_NAME_LENGTH ||
            tag.Name.Any(char.IsControl) || tag.ColorHex is not { Length: 7 } || tag.ColorHex[0] != '#' ||
            !tag.ColorHex.Skip(1).All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("The subtitle color tag ID, name, or HEX color is invalid.");
        }
        ProjectValidator.ValidateText(tag.Name);
    }

    /// <summary>Verified the complete set of tags and unique identities. Both cases where names are the same but colors differ, and where colors are the same but names differ are allowed.</summary>
    public static void Validate(ImmutableArray<SubtitleColorTag> tags)
    {
        if (tags.IsDefault || tags.Length > MAXIMUM_TAGS)
        {
            throw new InvalidDataException("The subtitle color tag collection is invalid or exceeds the count budget.");
        }
        var identities = new HashSet<Guid>();
        foreach (var tag in tags)
        {
            if (tag is null)
            {
                throw new InvalidDataException("A subtitle color tag cannot be null.");
            }
            Validate(tag);
            if (!identities.Add(tag.Id))
            {
                throw new InvalidDataException("Duplicate subtitle color tag ID.");
            }
        }
    }
}
