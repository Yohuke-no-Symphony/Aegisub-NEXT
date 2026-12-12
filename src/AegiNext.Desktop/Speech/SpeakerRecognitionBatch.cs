namespace AegiNext.Desktop.Speech;

internal delegate Task<IReadOnlyList<SpeakerRecognizedSegment>[]> SpeakerRecognitionBatch(IReadOnlyList<SpeakerRecognitionInput> windows,
    TimeSpan timeout, TimeSpan inactivityTimeout, Action<double> reportProgress, CancellationToken token);
