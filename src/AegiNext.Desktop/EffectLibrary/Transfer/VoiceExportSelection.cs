namespace AegiNext.Desktop.EffectLibrary.Transfer;

internal sealed record VoiceExportSelection(Guid VoiceId, string? SampleSha256, Guid? ModelId)
{
    internal bool Matches(EffectLibraryExportNode leaf) => leaf.Voice?.Speaker.Id == VoiceId &&
        (SampleSha256 is null && ModelId is null || SampleSha256 is not null && leaf.Clip?.Sha256 == SampleSha256 ||
            ModelId.HasValue && leaf.Model?.Id == ModelId);
}
