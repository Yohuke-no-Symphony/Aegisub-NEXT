using AegiNext.Core.Projects;

namespace AegiNext.Core.Tests.Projects;

/// <summary>Verify the model boundaries for subtitle styles. It is not required that the local global library has the corresponding preset.</summary>
public sealed class SubtitleStyleIdentityTests
{
    /// <summary>Both unassociated and associated with external presets can become valid project snapshots.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableOrNonemptyPresetIdentityIsValidWithoutAnExternalLibrary(bool associated)
    {
        var line = new SubtitleLine { StylePresetId = associated ? Guid.NewGuid() : null };
        ProjectValidator.Validate(Document(line));
    }

    /// <summary>An empty GUID does not constitute a valid style association.</summary>
    [Fact]
    public void EmptyPresetIdentityIsRejected()
    {
        Assert.Throws<InvalidDataException>(() => ProjectValidator.Validate(Document(new() { StylePresetId = Guid.Empty })));
    }

    private static ProjectDocument Document(SubtitleLine line)
    {
        return new()
        {
            Subtitles = [line],
            Layers = [new() { Id = line.Id, Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
        };
    }
}
