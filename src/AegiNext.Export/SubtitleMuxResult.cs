namespace AegiNext.Export;

/// <summary>The mux results that have been atomically committed; records the number of copied streams, as well as the output index and encoding for the newly added subtitle.</summary>
public sealed record SubtitleMuxResult(string OutputPath, int VideoStreamCount, int AudioStreamCount,
    int PreservedSubtitleStreamCount, int AddedSubtitleStreamIndex, string SubtitleCodec);
