using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Speech;

public static class SpeakerVoiceTraining
{
    public const int MINIMUM_REFERENCE_SAMPLES = 3 * SpeakerWaveFile.SAMPLE_RATE;
    public static MediaTime MinimumReferenceDuration { get; } = new(MINIMUM_REFERENCE_SAMPLES, SpeakerWaveFile.SAMPLE_RATE);
    public static bool IsEligible(SpeakerVoiceClip clip) => clip.Duration > MinimumReferenceDuration;

    public static IReadOnlyList<string> SpeakerColors { get; } = Array.AsReadOnly<string>(
        ["#6C9BDD", "#E09A66", "#62B4A4", "#B193D1", "#D67986", "#A7AA65", "#78AAC0"]);

    public static string SpeakerColor(uint index) => SpeakerColors[(int)(index % SpeakerColors.Count)];

    public static ProjectSpeaker CreateRole(string name, Guid? id = null)
    {
        var identity = id ?? Guid.NewGuid();
        var speaker = new ProjectSpeaker { Id = identity, Name = name.Trim(), Color = SpeakerColor((uint)identity.GetHashCode()) };
        speaker.Validate();
        return speaker;
    }

    public static SpeakerVoiceModel Create(SpeakerVoiceProfile role, IReadOnlyList<SpeakerVoiceClip> clips,
        SpeakerModelPackage package, IReadOnlyDictionary<string, float[]> vectors)
    {
        var available = role.Samples.Where(IsEligible).Select(clip => clip.Sha256).ToHashSet(StringComparer.Ordinal);
        if (clips.Count == 0 || clips.Any(clip => !available.Remove(clip.Sha256) || !vectors.ContainsKey(clip.Sha256)))
        {
            throw new InvalidDataException("Select distinct samples longer than three seconds with usable embeddings.");
        }
        var compatibility = new SpeakerVoiceModelCompatibility(package.Id, package.Files[0].Sha256,
            SpeakerModelCatalog.EmbeddingDimension(package.Id));
        return SpeakerVoiceModel.Create(role.Speaker.Id, checked(role.LastModelVersion + 1), compatibility,
            clips, clips.Select(clip => vectors[clip.Sha256]).ToArray(), SpeakerVoiceModel.Fingerprint(role.Samples));
    }
}
