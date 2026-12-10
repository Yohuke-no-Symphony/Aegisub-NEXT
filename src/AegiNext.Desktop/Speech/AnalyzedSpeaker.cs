namespace AegiNext.Desktop.Speech;

internal sealed record AnalyzedSpeaker(string SpeakerId, Guid? RoleId, string DisplayName, double? MatchScore);
