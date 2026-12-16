namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerVoiceReference(Guid RoleId, string Name, string AudioPath,
    string? Sha256 = null, bool CanUseVoxLock = false)
{
    internal float[] ReadAudio()
    {
        var wave = new SpeakerWaveFile(AudioPath);
        return wave.Read(0, (int)Math.Min(30 * SpeakerWaveFile.SAMPLE_RATE, wave.SampleCount));
    }
}
