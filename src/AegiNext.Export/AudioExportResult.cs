namespace AegiNext.Export;

/// <summary>The independently committed audio files, along with their source streams, encoding, and audio parameters have been verified.</summary>
public sealed record AudioExportResult(string OutputPath, int SourceStreamIndex, string Codec, int SampleRate, int Channels);
