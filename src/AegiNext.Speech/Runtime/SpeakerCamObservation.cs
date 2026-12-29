namespace AegiNext.Speech;

public sealed record SpeakerCamReference(SpeakerVoiceReference Reference, float[] Vector);

public sealed record SpeakerCamObservation(float[]? Vector, SpeakerMatchCandidate[] Matches)
{
    public SpeakerMatchCandidate? Winner(SpeakerRecognitionPolicy policy)
    {
        if (Matches.FirstOrDefault() is not { SupportingSamples: > 0 } best || best.Score < policy.Recognition ||
            Matches.Length > 1 && best.Score - Matches[1].Score < SpeakerRecognitionPolicy.ROLE_MARGIN)
        {
            return null;
        }
        return best;
    }
}
