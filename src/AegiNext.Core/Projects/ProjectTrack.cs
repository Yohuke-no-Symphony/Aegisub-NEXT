namespace AegiNext.Core.Projects;

/// <summary>Independent tracks that can accommodate subtitle, image, and shape clips; the tracks located at the front in the project array are displayed on the top layer.</summary>
public sealed record ProjectTrack
{
    public static Guid DEFAULT_TRACK_ID { get; } = new("7ae81f88-e3d5-4f36-baaa-2a46c25c0841");
    public static ProjectTrack Default { get; } = new() { Id = DEFAULT_TRACK_ID, Name = "Track" };
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "Track";
    public bool IsHidden { get; init; }
    public Guid? SpeakerId { get; init; }
    public SubtitleStyle? DefaultStyle { get; init; }
    public Guid? StylePresetId { get; init; }
    public string? StylePresetName { get; init; }
    public bool AutoApplyStyle { get; init; } = true;
}
