using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Speech;

internal sealed record SpeakerRecognitionInput(string AudioPath, MediaTimeRange Range);
