using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Speakers;

/// <summary>A library role can own recordings and independent, immutable recognition models.</summary>
public sealed record SpeakerVoiceProfile(ProjectSpeaker Speaker, ImmutableArray<SpeakerVoiceClip> Samples)
{
    public ImmutableArray<SpeakerVoiceModel> Models { get; init; } = [];
    public Guid? ActiveModelId { get; init; }
    public SpeakerVoiceModel? ActiveModel => ActiveModelId is { } id ? Models.FirstOrDefault(model => model.Id == id) : null;
    public int LastModelVersion { get; init; }
    public bool IsPartial { get; init; }
}
