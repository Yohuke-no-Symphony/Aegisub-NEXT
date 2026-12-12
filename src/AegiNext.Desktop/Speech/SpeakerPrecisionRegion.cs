namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerPrecisionRegion(long Start, long End, SpeakerInferenceTurn? Turn,
    bool ReviewActivity = false, bool Unassigned = false)
{
    internal bool HasAudio => Turn is null || !Turn.RequiresTargetAudio || Turn.StemFile is not null;
}
