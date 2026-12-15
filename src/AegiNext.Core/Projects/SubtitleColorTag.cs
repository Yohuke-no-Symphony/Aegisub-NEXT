namespace AegiNext.Core.Projects;

/// <summary>The stable identity, name, and opaque sRGB color of the subtitle classification marker; independently defined during project storage.</summary>
public sealed record SubtitleColorTag
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = string.Empty;
    public string ColorHex { get; init; } = "#000000";
}
