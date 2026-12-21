using System.Security.Cryptography;
using System.Text;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Speech;
using AegiNext.Inference;

namespace AegiNext.Desktop.Workspace;

internal sealed record SpeakerAnalysisPreview(Guid ResultId, MediaTime Start, MediaTime End,
    IReadOnlyList<ProjectSpeaker> Speakers, IReadOnlyList<SpeakerTurnPreview> Turns)
{
    internal IReadOnlyList<StageExecution> Executions { get; init; } = [];
    internal string? ComputeFallbackReason { get; init; }
    internal string TimingMode { get; init; } = "activity_only";
    internal IReadOnlyList<SpeakerIncompatibleModel> IncompatibleModels { get; init; } = [];
    internal string? TimingFallbackReason { get; init; }
    internal Guid? TimingResultId { get; init; }
    internal bool TimingReused { get; init; }
    internal int CandidateCount { get; init; }

    internal static SpeakerAnalysisPreview Create(SpeakerAnalysisResult result, MediaTimeRange range,
        IReadOnlyDictionary<Guid, ProjectSpeaker> profiles)
    {
        var groups = result.Speakers.ToDictionary(item => item.SpeakerId, StringComparer.Ordinal);
        var references = result.Speakers.SelectMany(item => item.VideoEvidence)
            .Select(item => SpeakerInferenceWorker.SpeakerId(item.GroupIndex));
        var groupIds = groups.Keys.Union(references, StringComparer.Ordinal)
            .ToDictionary(key => key, key => AnalysisId("group", key), StringComparer.Ordinal);
        var identities = new Dictionary<string, (Guid Id, ProjectSpeaker Role)>(StringComparer.Ordinal);
        foreach (var identity in result.Speakers.GroupBy(IdentityKey, StringComparer.Ordinal))
        {
            var speaker = identity.FirstOrDefault(item => item.RoleId.HasValue) ?? identity.First();
            var role = speaker.RoleId is { } id && profiles.TryGetValue(id, out var known) ? known : new ProjectSpeaker
            {
                Id = speaker.RoleId ?? AnalysisId("anonymous", identity.Key),
                Name = speaker.RoleId.HasValue ? speaker.DisplayName : Localization.Format("Speaker.Number", identities.Count + 1),
                Color = SpeakerVoiceLibraryService.SpeakerColor((uint)identities.Count)
            };
            identities.Add(identity.Key, (AnalysisId("identity", identity.Key), role));
        }

        var turns = result.Turns.Select(turn =>
        {
            var found = groups.TryGetValue(turn.SpeakerId, out var evidence);
            var identity = evidence is null ? default : identities[IdentityKey(evidence)];
            var suggested = turn.SuggestedSpeakerId ?? evidence?.SuggestedSpeakerId;
            var reason = turn.ReviewReason ?? (evidence?.RoleId is null ? "speaker_identity_uncertain" : null);
            if (evidence?.RoleId is { } recognized && suggested.HasValue && suggested != recognized &&
                reason is null or "speaker_identity_uncertain")
            {
                reason = "speaker_identity_conflict";
            }
            if (turn.EndSample - turn.StartSample < SpeakerTimingAlignment.SHORT_SAMPLES)
            {
                reason ??= "speaker_fragment";
            }
            return new SpeakerTurnPreview(Guid.NewGuid(), identity.Role?.Id ?? Guid.Empty,
                turn.Start, turn.End, string.Empty, turn.IsOverlap,
                reason, turn.IsolatedAudioPath is not null, turn.Index, evidence?.MatchScore)
            {
                GroupId = found ? groupIds[turn.SpeakerId] : null,
                IdentityId = found ? identity.Id : null,
                IdentitySource = evidence?.IdentitySource ?? "unassigned",
                RecognizedSpeakerId = evidence?.RoleId,
                CandidateIndices = turn.CandidateIndices,
                TimingReason = turn.TimingReason,
                SuggestedSpeakerId = suggested,
                LocalCandidates = turn.LocalCandidates,
                Candidates = evidence?.Candidates ?? [],
                VideoEvidence = evidence?.VideoEvidence ?? [],
                SampleEvidence = evidence?.SampleEvidence ?? [],
                EvidenceSamples = evidence?.EvidenceSamples ?? 0,
                EvidenceCount = evidence?.EvidenceCount ?? 0
            };
        }).ToArray();
        return new(result.ResultId, range.Start, range.End,
            identities.Values.Select(identity => identity.Role).DistinctBy(role => role.Id).ToArray(), turns)
        {
            IncompatibleModels = result.IncompatibleModels,
            Executions = result.Executions,
            ComputeFallbackReason = result.ComputeFallbackReason,
            TimingMode = result.TimingMode,
            TimingFallbackReason = result.TimingFallbackReason,
            TimingResultId = result.TimingResultId,
            TimingReused = result.TimingReused,
            CandidateCount = result.CandidateCount,
            GroupIds = groupIds
        };

        Guid AnalysisId(string kind, string key) =>
            new(SHA256.HashData(Encoding.UTF8.GetBytes($"{result.ResultId:N}/{kind}/{key}")).AsSpan(0, 16));

        static string IdentityKey(AnalyzedSpeaker speaker) => speaker.IdentityIndex is { } index
            ? SpeakerInferenceWorker.SpeakerId(index) : speaker.SpeakerId;
    }

    private IReadOnlyDictionary<string, Guid> GroupIds { get; init; } = new Dictionary<string, Guid>();

    internal Guid? FindGroup(int index) =>
        GroupIds.TryGetValue(SpeakerInferenceWorker.SpeakerId(index), out var id) ? id : null;
}
