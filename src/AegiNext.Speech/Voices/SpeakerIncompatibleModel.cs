namespace AegiNext.Speech;

public sealed record SpeakerIncompatibleModel(Guid RoleId, string Name, Guid ModelVersionId, string RequiredModelId)
{
    public bool IsCompatible => false;
}
