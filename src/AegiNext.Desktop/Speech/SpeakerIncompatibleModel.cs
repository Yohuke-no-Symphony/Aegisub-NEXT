namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerIncompatibleModel(Guid RoleId, string Name, Guid ModelVersionId, string RequiredModelId)
{
    public bool IsCompatible => false;
}
